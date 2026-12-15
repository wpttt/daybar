import Foundation

// 全局通知名。
//
// 单独放一个文件：离屏预览工具（macos/Tools）要编译 Shared + App 的视图，
// 但不能带上 AppMain.swift（那里有 @main，会和工具的 @main 抢 _main 符号）。
extension Notification.Name {
    static let dayBarQuickAdd = Notification.Name("DayBar.quickAdd")
    static let dayBarOpenTask = Notification.Name("DayBar.openTask")
    /// agent 推来的到期提醒。由 AppDelegate 监听并弹系统通知。
    ///
    /// ⚠️ 不能挂在工作台窗口的 `.onChange` 上：窗口一关，视图就没了，
    /// 提醒也跟着丢——用户看到的就是「任务到期了 mac 端毫无反应」。
    static let dayBarReminder = Notification.Name("DayBar.reminder")
    /// 工作台窗口就绪了（AppDelegate 在窗口出现时发）。
    ///
    /// 深链可能比窗口先到（用户早就关掉了工作台），这时先把要打开的任务挂起，
    /// 等窗口出来再通过它交付——否则深链会石沉大海。
    static let dayBarWorkbenchReady = Notification.Name("DayBar.workbenchReady")
}
