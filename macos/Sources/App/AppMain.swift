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
                // 不再在根视图上写 minWidth：SwiftUI 会把它压给详情列，
                // 侧栏 176 + 详情 980 = 1156，窄窗口展开侧栏时约束冲突，
                // 工具栏条目被清空、冒出 `»` 溢出按钮并打断展开动画。
                // 窗口最小尺寸改由 WorkbenchChrome 直接设到窗口的 contentMinSize。
                .frame(minHeight: 640)
                .onAppear {
                    delegate.client = client
                    // 深链/通知点击时，窗口可能已经被用户关掉了——
                    // 由代理回调把工作台叫回前台。
                    delegate.revealWorkbench = { revealWorkbench() }
                    client.start()
                    statusItem.install(client: client)
                    // 工作台窗口可能被用户关掉，菜单栏各项要能把它叫回来
                    statusItem.onRevealMain = { revealWorkbench() }
                    // 菜单栏列表点任务：窗口由那边叫出来，这里只负责把任务交过去。
                    statusItem.onOpenTask = { uid in delegate.deliverOpenTask(uid: uid) }
                    // 窗口刚创建时可能还带着系统外观，重新贴一次当前主题
                    // （否则切到深色后工作台还是浅色）。
                    ThemeRuntime.reapplyAppearance()
                }
                // 顶栏背景默认隐藏、光标进入时渐变为顶栏着色；标题始终显示。
                // 用视图自取窗口：按标题 / identifier 去 NSApp.windows 里找不可靠
                // （实测 identifier 是 main-AppWindow-1，不等于 "main"）。
                .background(WindowAccessor { window in
                    WorkbenchChrome.shared.apply(to: window)
                })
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
        } else {
            openWindow(id: "main")
        }
        // 兜底：万一新旧各开了一个（重开时最容易发生），把多出来的关掉，
        // 保证「屏幕上永远只有一个工作台」。
        WorkbenchWindow.keepSingle(after: [0.35, 1.0])
    }
}

/// 找已打开的工作台窗口。
enum WorkbenchWindow {
    /// SwiftUI 给 `WindowGroup(id: "main")` 的窗口带 identifier，
    /// 但不同系统版本不一定都有，所以再按标题兜一次。
    @MainActor
    static func existing() -> NSWindow? {
        let candidates = NSApp.windows.filter { ($0.isVisible || $0.canBecomeMain) && $0.sheetParent == nil }
        return candidates.first { window in
            if let id = window.identifier?.rawValue, id == "main" { return true }
            return window.title == WorkbenchWindow.title
        } ?? candidates.first { $0.title == WorkbenchWindow.title }
    }

    /// 工作台窗口标题（与 Info.plist 的 CFBundleDisplayName 一致）。
    static let title = "DayBar"

    /// 屏幕上只留一个工作台窗口：多出来的关掉。
    ///
    /// 什么时候会多出来：重开工作台时两条路可能各开一个——
    /// SwiftUI 的 `WindowGroup` 自己响应 reopen 会开一个，
    /// 应用这边 `openWindow(id:)` 又开一个。
    /// （实测：关掉窗口后点 Dock 图标 → 2 个工作台。）
    /// 不变量比「谁来开的」重要：用户永远只该看到一个工作台。
    ///
    /// ⚠️ 必须排除 sheet：标题从「DayBar 桌面日历」缩成「DayBar」之后，
    /// 登录 / 快速录入 / 任务编辑器这些 sheet 挂着的窗口也可能带同一个标题，
    /// 不排除的话「只留一个」会把正在用的 sheet 关掉。
    ///
    /// - Parameter delays: 延迟多少秒后各检查一次（异步开窗可能比一次检查晚）。
    @MainActor
    static func keepSingle(after delays: [TimeInterval] = []) {
        func sweep() {
            let wins = NSApp.windows.filter { $0.title == title && $0.sheetParent == nil }
            guard wins.count > 1 else { return }
            let keep = wins.first(where: { $0.isKeyWindow })
                ?? wins.first(where: { $0.isMainWindow })
                ?? wins[wins.count - 1]
            for w in wins where w !== keep {
                w.close()
            }
        }
        for d in delays {
            DispatchQueue.main.asyncAfter(deadline: .now() + d) { sweep() }
        }
    }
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

    func applicationWillFinishLaunching(_ notification: Notification) {
        // 不让系统保存/恢复窗口状态。
        //
        // 以前 build.sh 每次构建都删 Saved Application State，来绕开
        // 「系统尝试恢复一个已经不存在的场景 → 新版一个窗口都开不出来」——
        // 那是把用户的数据当临时文件使（构建脚本有权改用户的桌面状态？）。
        //
        // 现在从根上不写：NSQuitAlwaysKeepsWindows = false 之后系统不再保存窗口状态，
        // 也就不会有陈旧状态可恢复。工作台是单窗口应用，位置由 .defaultSize 兜底。
        UserDefaults.standard.set(false, forKey: "NSQuitAlwaysKeepsWindows")
    }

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
    }

    func application(_ application: NSApplication, open urls: [URL]) {
        for url in urls { handle(url: url) }
    }

    // MARK: - 后台常驻

    /// 关掉最后一个窗口**不退出**：菜单栏图标要继续常驻。
    ///
    /// SwiftUI 的 `WindowGroup` 默认是「最后一个窗口关掉就退出」，
    /// 对一个常驻菜单栏的应用来说这等于「关掉工作台 = 整个软件没了」——
    /// 菜单栏图标、同步、到期提醒全断。用户要的是「关窗口 ≠ 退出」。
    ///
    /// agent 本身是独立的 launchd 进程，关窗口不影响它；
    /// 这里保的是**主程序**的进程（菜单栏图标 + 通知 + 快捷键）。
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool {
        false
    }

    /// 点 Dock 图标 → 把工作台叫回来。
    ///
    /// 窗口已经被关掉时（后台常驻状态），Dock 图标就是「重新打开工作台」的入口。
    ///
    /// ⚠️ 这里**必须自己处理**（返回 true）：返回 false 等于交给系统的标准重开行为，
    /// 而 SwiftUI 的 `WindowGroup` 并不实现它——实测点了 Dock 图标窗口也不出来。
    ///
    /// ⚠️ 但也不能**立刻**自己开窗：SwiftUI 对 reopen 的响应是**异步**的，
    /// 此刻去查「有没有工作台窗口」一定查不到（窗口还没建好），
    /// 于是自己再 `openWindow` 一次 → 屏幕上两个工作台。
    /// 所以先等 SwiftUI 开出来，晚一拍再决定要不要补。
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        if !flag {
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.45) {
                self.revealWorkbench?()
            }
        }
        return true
    }

    private func handle(url: URL) {
        guard url.scheme == "daybar" else { return }
        let uid = url.pathComponents.filter { $0 != "/" }.first ?? url.lastPathComponent
        guard !uid.isEmpty else { return }
        openTask(uid: uid)
    }

    /// 打开某个任务：先把工作台叫出来（窗口可能已经关了），再把任务交给它。
    private func openTask(uid: String) {
        DispatchQueue.main.async {
            NSApp.activate(ignoringOtherApps: true)
            self.revealWorkbench?()
            TaskOpener.shared.request(uid)
        }
    }

    /// 菜单栏列表点任务：工作台那边已经把窗口叫出来了，这里只负责把任务交过去。
    func deliverOpenTask(uid: String) {
        TaskOpener.shared.request(uid)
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
