import SwiftUI
import AppKit
import UserNotifications
import Carbon.HIToolbox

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

    var body: some Scene {
        WindowGroup {
            WorkbenchView(client: client)
                .frame(minWidth: 980, minHeight: 640)
                .onAppear {
                    delegate.client = client
                    client.start()
                }
                .onChange(of: client.pendingReminder) { _, task in
                    guard let task else { return }
                    NotificationPresenter.postReminder(task)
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
            }
        }

        MenuBarExtra {
            MenuBarContent(client: client)
        } label: {
            Image(systemName: "calendar")
        }
        .menuBarExtraStyle(.menu)
    }
}

extension Notification.Name {
    static let dayBarQuickAdd = Notification.Name("DayBar.quickAdd")
    static let dayBarOpenTask = Notification.Name("DayBar.openTask")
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

final class AppDelegate: NSObject, NSApplicationDelegate {
    var client: DayBarClient?
    private var hotKeyRef: EventHotKeyRef?
    private var hotKeyHandler: EventHandlerRef?
    private var pendingTaskUid: String?

    func applicationDidFinishLaunching(_ notification: Notification) {
        // 深链：daybar://task/<uid>
        if let url = NSAppleEventManager.shared().currentAppleEvent?.paramDescriptor(forKeyword: keyDirectObject) as? URL {
            handle(url: url)
        }
        requestNotificationPermission()
        registerGlobalHotKey()
    }

    func application(_ application: NSApplication, open urls: [URL]) {
        for url in urls { handle(url: url) }
    }

    private func handle(url: URL) {
        guard url.scheme == "daybar" else { return }
        let uid = url.pathComponents.filter { $0 != "/" }.first ?? url.lastPathComponent
        guard !uid.isEmpty else { return }
        pendingTaskUid = uid
        DispatchQueue.main.async {
            NSApp.activate(ignoringOtherApps: true)
            NotificationCenter.default.post(name: .dayBarOpenTask, object: uid)
        }
    }

    private func requestNotificationPermission() {
        UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound]) { _, _ in }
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

// MARK: - 提醒通知

/// agent 检测到任务到期时会通过 socket 推 reminder 事件，
/// 这里把它转成 macOS 原生通知（与 Windows 端的 toast 提醒对应）。
enum NotificationPresenter {
    static func postReminder(_ task: TaskDTO) {
        let content = UNMutableNotificationContent()
        content.title = "任务到期"
        content.body = task.title
        content.sound = .default
        if !task.notes.isEmpty { content.subtitle = task.notes }

        let key = task.uid.isEmpty ? String(task.id) : task.uid
        let request = UNNotificationRequest(
            identifier: "reminder-\(key)-\(Int(Date().timeIntervalSince1970))",
            content: content,
            trigger: nil)
        UNUserNotificationCenter.current().add(request)
    }
}

// MARK: - 托盘菜单

struct MenuBarContent: View {
    @ObservedObject var client: DayBarClient

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            HStack(spacing: 6) {
                Image(systemName: "calendar")
                Text("DayBar")
                    .fontWeight(.semibold)
                if !client.connected {
                    Text("未连接")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
            }
            .padding(.bottom, 2)

            Divider()

            Button("打开工作台") {
                NSApp.activate(ignoringOtherApps: true)
                // 主窗口已存在时靠 URL Scheme 唤起不可靠，这里用通知 + AppKit 兜底
                NotificationCenter.default.post(name: .dayBarOpenTask, object: "")
            }
            Button("快速录入…") {
                NotificationCenter.default.post(name: .dayBarQuickAdd, object: nil)
            }
            Button("立即同步") {
                Task { await client.forceSync() }
            }
            .disabled(!client.connected)

            Divider()

            if let err = client.lastError {
                Text(err)
                    .font(.caption)
                    .foregroundStyle(.red)
                    .lineLimit(2)
            }

            Button("退出 DayBar") {
                NSApp.terminate(nil)
            }
        }
        .padding(6)
    }
}
