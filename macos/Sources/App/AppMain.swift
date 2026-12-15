import SwiftUI
import AppKit
import UserNotifications
import Carbon.HIToolbox
import os

// DayBar macOS 主程序。
//
// 进程分工（见 docs/macOS开发计划.md）：
//   daybar-agent（.NET）持有数据库与同步循环 → SwiftUI 主程序只做展示与交互；
//   WidgetKit 小组件读 agent 写出的快照，点按钮写命令给 agent。
// 所以主程序退出不影响同步，小组件照样是新的。

@main
struct DayBarApp: App {
    @StateObject private var client = DayBarClient()
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var delegate
    @Environment(\.openWindow) private var openWindow

    /// 菜单栏图标：左键待办列表、右键操作菜单。
    @State private var statusItem = StatusItemController()

    var body: some Scene {
        // id "main"：菜单栏要能把已关闭的工作台窗口叫回来（openWindow(id:)）
        WindowGroup(id: "main") {
            WorkbenchView(client: client)
                .frame(minWidth: 980, minHeight: 640)
                .onAppear {
                    delegate.client = client
                    // 深链/通知点击时，窗口可能已经被用户关掉了——
                    // 由代理回调把工作台叫回前台。
                    delegate.revealWorkbench = { revealWorkbench() }
                    client.start()
                    statusItem.install(client: client)
                    // 工作台窗口可能被用户关掉，菜单栏各项要能把它叫回来
                    statusItem.onRevealMain = { revealWorkbench() }
                    // 窗口刚创建时可能还带着系统外观，重新贴一次当前主题
                    // （否则切到深色后工作台还是浅色）。
                    ThemeRuntime.reapplyAppearance()
                    // 告诉代理「工作台已就绪」：之前挂起（比如深链先到、窗口后开）
                    // 的打开任务请求现在可以交付了。
                    NotificationCenter.default.post(name: .dayBarWorkbenchReady, object: nil)
                }
        }
        .windowToolbarStyle(.unified)
        .defaultSize(width: 1180, height: 760)
        .commands {
            CommandGroup(replacing: .newItem) { }
            CommandMenu("任务") {
                Button("快速录入…") { NotificationCenter.default.post(name: .dayBarQuickAdd, object: nil) }
                    .keyboardShortcut("d", modifiers: [.command, .shift])
                Divider()
                Button("立即同步") { Task { await client.forceSync() } }
                    .keyboardShortcut("r", modifiers: [.command, .shift])
                    .disabled(!client.connected)
                Divider()
                // 和菜单栏图标右键同一个菜单
                Button("菜单栏操作菜单…") { statusItem.showActionMenu() }
                    .keyboardShortcut("m", modifiers: [.command, .shift])
            }
        }
    }

    /// 把工作台叫到前面。
    ///
    /// ⚠️ `WindowGroup` 的 `openWindow(id:)` **每次都会新开一个窗口**，
    /// 点几次菜单栏图标就多几个工作台，堆在那儿关不掉。
    /// 用户要的是「已经开着就把它提到最前面，没有才新建」。
    @MainActor
    private func revealWorkbench() {
        if let existing = WorkbenchWindow.existing() {
            existing.makeKeyAndOrderFront(nil)
            NSApp.activate(ignoringOtherApps: true)
            return
        }
        openWindow(id: "main")
    }
}

/// 找已打开的工作台窗口。
enum WorkbenchWindow {
    /// SwiftUI 给 `WindowGroup(id: "main")` 的窗口带 identifier，
    /// 但不同系统版本不一定都有，所以再按标题兜一次。
    @MainActor
    static func existing() -> NSWindow? {
        let candidates = NSApp.windows.filter { $0.isVisible || $0.canBecomeMain }
        return candidates.first { window in
            if let id = window.identifier?.rawValue, id == "main" { return true }
            return window.title == WorkbenchWindow.title
        } ?? candidates.first { $0.title == WorkbenchWindow.title }
    }

    /// 工作台窗口标题（与 Info.plist 的 CFBundleDisplayName 一致）。
    static let title = "DayBar 桌面日历"
}

// MARK: - 应用代理

/// Carbon 事件回调必须是 C 函数指针，不能用闭包（会带捕获上下文）。
/// 这里用文件级函数，热键触发后转到主线程发通知。
private func dayBarHotKeyProc(_ callRef: EventHandlerCallRef?,
                              _ event: EventRef?,
                              _ userData: UnsafeMutableRawPointer?) -> OSStatus {
    guard let event else { return noErr }
    var gotID = EventHotKeyID()
    let err = GetEventParameter(
        event,
        EventParamName(truncatingIfNeeded: kEventParamDirectObject),
        EventParamType(truncatingIfNeeded: typeEventHotKeyID),
        nil,
        MemoryLayout<EventHotKeyID>.size,
        nil,
        &gotID)
    guard err == noErr, gotID.id == 1 else { return noErr }
    DispatchQueue.main.async {
        NotificationCenter.default.post(name: .dayBarQuickAdd, object: nil)
    }
    return noErr
}

final class AppDelegate: NSObject, NSApplicationDelegate, UNUserNotificationCenterDelegate {
    var client: DayBarClient?
    /// 把工作台窗口叫到前台（AppMain 注入）。窗口被用户关掉时，深链/通知点击要靠它把窗口叫回来。
    var revealWorkbench: (() -> Void)?
    private var hotKeyRef: EventHotKeyRef?
    private var hotKeyHandler: EventHandlerRef?
    /// 还没交给工作台视图的任务 uid。
    ///
    /// 窗口可能已经被用户关掉了，深链到达时没有视图可接收；
    /// 先挂在这里，等工作台窗口重新出来（.dayBarWorkbenchReady）再交出去。
    private var pendingTaskUid: String?

    func applicationDidFinishLaunching(_ notification: Notification) {
        // 深链：daybar://task/<uid>
        if let url = NSAppleEventManager.shared().currentAppleEvent?.paramDescriptor(forKeyword: keyDirectObject) as? URL {
            handle(url: url)
        }
        requestNotificationPermission()
        registerGlobalHotKey()
        // 通知点了要能打开对应的任务
        UNUserNotificationCenter.current().delegate = self
        // 到期提醒在这里统一弹：AppDelegate 跟 App 同生共死，
        // 跟工作台窗口没关系——窗口关着、开着都不影响提醒。
        NotificationCenter.default.addObserver(
            forName: .dayBarReminder,
            object: nil,
            queue: .main
        ) { note in
            guard let event = note.object as? ReminderEvent else { return }
            NotificationPresenter.postReminder(event)
        }
        // 工作台窗口出来了：把之前挂起的任务交出去
        NotificationCenter.default.addObserver(
            forName: .dayBarWorkbenchReady,
            object: nil,
            queue: .main
        ) { [weak self] _ in
            self?.deliverPendingTask()
        }
    }

    func application(_ application: NSApplication, open urls: [URL]) {
        for url in urls { handle(url: url) }
    }

    private func handle(url: URL) {
        guard url.scheme == "daybar" else { return }
        let uid = url.pathComponents.filter { $0 != "/" }.first ?? url.lastPathComponent
        guard !uid.isEmpty else { return }
        openTask(uid: uid)
    }

    /// 打开某个任务：先把工作台叫出来（窗口可能已经关了），再把任务交给它。
    private func openTask(uid: String) {
        pendingTaskUid = uid
        DispatchQueue.main.async {
            NSApp.activate(ignoringOtherApps: true)
            self.revealWorkbench?()
            self.deliverPendingTask()
        }
    }

    /// 把挂起的任务交给当前活着的工作台视图；没有活着的就继续挂着。
    private func deliverPendingTask() {
        guard let uid = pendingTaskUid else { return }
        pendingTaskUid = nil
        NotificationCenter.default.post(name: .dayBarOpenTask, object: uid)
    }

    // MARK: 通知回调

    /// App 在前台时也要弹横幅（默认行为是前台不弹）。
    func userNotificationCenter(_ center: UNUserNotificationCenter,
                                willPresent notification: UNNotification) async -> UNNotificationPresentationOptions {
        [.banner, .sound, .list]
    }

    /// 点了通知 → 打开对应任务。
    func userNotificationCenter(_ center: UNUserNotificationCenter,
                                didReceive response: UNNotificationResponse) async {
        let userInfo = response.notification.request.content.userInfo
        guard let uid = userInfo["taskUid"] as? String, !uid.isEmpty else { return }
        openTask(uid: uid)
    }

    private func requestNotificationPermission() {
        UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound]) { granted, error in
            AppLog.reminder.info("通知授权结果 granted=\(granted, privacy: .public) error=\(error?.localizedDescription ?? "无", privacy: .public)")
        }
        // 把当前授权状态也打一条：提醒不响时，第一件事就是确认这个值
        // （2 = 已授权 / 1 = 未决定 / 0 = 已拒绝）。
        UNUserNotificationCenter.current().getNotificationSettings { settings in
            AppLog.reminder.info("通知授权状态 status=\(settings.authorizationStatus.rawValue, privacy: .public) banner=\(settings.alertSetting.rawValue, privacy: .public)")
        }
    }

    // MARK: 全局热键

    /// Ctrl + Option + D → 快速录入。
    /// 用 Carbon 的 RegisterEventHotKey：它**不需要「辅助功能」权限**，
    /// 而 NSEvent 的全局监听与 CGEventTap 都需要用户手动授权。
    private func registerGlobalHotKey() {
        guard let target = GetApplicationEventTarget() else { return }
        let hotKeyID = EventHotKeyID(signature: OSType(0x4442_4152), id: 1)  // 'DBAR'

        // 监听 kEventHotKeyPressed。InstallEventHandler 收的是 EventTypeSpec **数组**。
        let eventTypes = [EventTypeSpec(
            eventClass: OSType(truncatingIfNeeded: kEventClassKeyboard),
            eventKind: UInt32(truncatingIfNeeded: kEventHotKeyPressed))]

        var handlerRef: EventHandlerRef?
        let status = eventTypes.withUnsafeBufferPointer { buf in
            InstallEventHandler(
                target,
                dayBarHotKeyProc,
                1,
                buf.baseAddress,
                nil,
                &handlerRef)
        }
        guard status == noErr else { return }
        hotKeyHandler = handlerRef

        // keyCode 用 ANSI 键位，modifier 用 Carbon 的掩码。
        // 参数顺序：code, modifiers, hotKeyID, target, options, outRef
        var ref: EventHotKeyRef?
        let regStatus = RegisterEventHotKey(
            UInt32(truncatingIfNeeded: kVK_ANSI_D),
            UInt32(truncatingIfNeeded: controlKey | optionKey),
            hotKeyID,
            target,
            0,
            &ref)
        if regStatus == noErr { hotKeyRef = ref }
    }

    deinit {
        if let hotKeyRef { UnregisterEventHotKey(hotKeyRef) }
        if let hotKeyHandler { RemoveEventHandler(hotKeyHandler) }
    }
}
