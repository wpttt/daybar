import Foundation

// 全局通知名。
//
// 单独放一个文件：离屏预览工具（macos/Tools）要编译 Shared + App 的视图，
// 但不能带上 AppMain.swift（那里有 @main，会和工具的 @main 抢 _main 符号）。
extension Notification.Name {
    static let dayBarQuickAdd = Notification.Name("DayBar.quickAdd")
    static let dayBarOpenTask = Notification.Name("DayBar.openTask")
}
