import AppKit
import Foundation
import UserNotifications
import os

// 到期提醒 → macOS 原生通知。
//
// 单独成文件（不放在 AppMain.swift 里）：离屏预览工具（macos/Tools）要编译
// Shared + App 的视图，但不能带上 AppMain.swift（那里有 @main，会抢 _main 符号）。

/// 提醒相关的日志。
///
/// 用统一日志（os_log）而不是 NSLog：NSLog 写的是 stderr，
/// 而主程序是被 `open` 启动的，stderr 接的是 /dev/null —— 一条都留不下来。
/// 提醒不响的时候要能查「到底弹没弹、报了什么错」，所以必须走 log stream。
enum AppLog {
    static let reminder = Logger(subsystem: "top.daybar.app", category: "reminder")
}

/// agent 检测到任务到期时会通过 socket 推 reminder 事件，
/// 这里把它转成 macOS 原生通知（与 Windows 端的 toast 提醒对应）。
///
/// 走 `UNUserNotificationCenter` 而不是自己画窗口，这样：
///   · 表现和系统通知一致（横幅 / 通知中心 / 聚焦模式静音）；
///   · 自动进入「通知中心」历史，锁屏也能看到；
///   · 同一个任务的多次提醒自动归到一条线程里（threadIdentifier）；
///   · 点了通知能直接打开对应任务。
enum NotificationPresenter {
    /// 弹一条到期提醒。
    ///
    /// - Parameter event: agent 推来的提醒事件，含档位与已翻译好的文案。
    static func postReminder(_ event: ReminderEvent) {
        let task = event.task
        let content = UNMutableNotificationContent()
        // 标题是任务名，副标题才是提醒档位（系统通知就是这么读的）
        content.title = task.title.isEmpty ? "任务到期提醒" : task.title
        content.subtitle = event.headline.isEmpty ? "任务到期提醒" : event.headline
        content.sound = .default

        // 正文放时间与备注，别把副标题撑太长
        var body: [String] = []
        if !event.detail.isEmpty { body.append(event.detail) }
        if !task.notes.isEmpty { body.append(task.notes) }
        if !body.isEmpty { content.body = body.joined(separator: "\n") }

        // 同一个任务的多档提醒归到一条线程，通知中心里不会刷屏。
        let key = task.uid.isEmpty ? String(task.id) : task.uid
        content.threadIdentifier = "task-\(key)"
        // 点了通知能直接打开这个任务。
        content.userInfo = ["taskUid": task.uid, "taskId": task.id]

        // 到期（stage >= 4）以后是「最后期限」，值得打断用户；
        // 提前提醒只是提示，温和一点。
        // 注意：没有 Time Sensitive 权限时系统会自动降级成 active，不会不弹。
        //
        // 0.2.0：仅起始任务的每日提醒档位从 100 起（TaskReminder.StageDailyBase），
        // 也会命中这条「最后期限」判断——每天 09:00 的那一次同样值得打断用户。
        // 档位本身由 Core 判定，这里不重算（避免两端算出不同的宽限期）。
        if event.stage >= 4 {
            content.interruptionLevel = .timeSensitive
        } else {
            content.interruptionLevel = .active
        }

        // identifier 里带上档位，同一档重发不会互相覆盖成"已读"。
        let request = UNNotificationRequest(
            identifier: "reminder-\(key)-\(event.stage)-\(Int(Date().timeIntervalSince1970))",
            content: content,
            trigger: nil)
        UNUserNotificationCenter.current().add(request) { error in
            // 没授权时这里会报错（或静默丢弃），记一笔便于排查「提醒不响」。
            if let error {
                AppLog.reminder.error("通知投递失败 stage=\(event.stage, privacy: .public) error=\(error.localizedDescription, privacy: .public)")
            } else {
                // ⚠️ **不要把任务标题写进日志**。
                // 统一日志（os_log）是明文落盘的，任何能读这台机器日志的人
                // 都能看到用户的任务内容——那等于把「本机可见的数据」变成
                // 「谁都能翻的流水」。只记档位与任务 id，够定位问题就行。
                AppLog.reminder.info("通知已投递 stage=\(event.stage, privacy: .public) uid=\(key, privacy: .private)")
            }
        }
    }

    /// 发一条测试通知：用来确认「系统通知到底通不通」。
    ///
    /// 提醒不响有好几种原因（没授权、专注模式、agent 没跑），
    /// 一条测试通知能把「系统通知这条路本身」和「提醒判定」分开。
    static func postTest() {
        let content = UNMutableNotificationContent()
        content.title = "DayBar 测试通知"
        content.subtitle = "通知通道正常"
        content.body = "如果你看到这条，说明系统通知是通的，到期提醒也会以同样的方式弹出来。"
        content.sound = .default
        content.threadIdentifier = "task-test"

        let request = UNNotificationRequest(
            identifier: "test-\(Int(Date().timeIntervalSince1970))",
            content: content,
            trigger: nil)
        UNUserNotificationCenter.current().add(request) { error in
            if let error {
                AppLog.reminder.error("测试通知投递失败 error=\(error.localizedDescription, privacy: .public)")
            } else {
                AppLog.reminder.info("测试通知已投递")
            }
        }
    }

    /// 当前通知授权状态（设置页用来提示「系统通知没开，mac 端不会提醒」）。
    static func authorizationStatus() async -> UNAuthorizationStatus {
        await UNUserNotificationCenter.current().notificationSettings().authorizationStatus
    }

    /// 打开系统的「通知」设置面板（授权被拒时给用户一个入口）。
    @MainActor
    static func openNotificationSettings() {
        if let url = URL(string: "x-apple.systempreferences:com.apple.Notifications-Settings.extension") {
            NSWorkspace.shared.open(url)
        }
    }
}
