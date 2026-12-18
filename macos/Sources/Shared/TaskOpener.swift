import Foundation

/// 「打开某个任务」请求的暂存处。
///
/// 工作台窗口可能还没挂上——用户早就把它关了，深链却在这时到了；
/// 或者菜单栏列表点任务时窗口正在被叫出来。这时候直接发通知没人收，
/// 任务就丢了（表现为「点了任务没反应」）。
///
/// 以前菜单栏列表的做法是「每 200ms 重发一次通知、最多 6 次」：
/// 又慢又吵，窗口开得更慢时照丢。
///
/// 现在改成事件驱动：请求先记在这里，工作台视图一挂上来就来取；
/// 视图已经活着的话，通知当场就送到。
final class TaskOpener {
    static let shared = TaskOpener()

    private let lock = NSLock()
    private var pendingUid: String?

    /// 有人要打开某个任务。
    func request(_ uid: String) {
        guard !uid.isEmpty else { return }
        lock.lock()
        pendingUid = uid
        lock.unlock()
        // 视图活着的话当场就送到；没活着就等它挂上来时来取。
        NotificationCenter.default.post(name: .dayBarOpenTask, object: uid)
    }

    /// 工作台视图挂上来时取走挂起的请求（取走即清空）。
    func takePending() -> String? {
        lock.lock()
        defer { lock.unlock() }
        let uid = pendingUid
        pendingUid = nil
        return uid
    }

    /// 已经送出去了就别再留着（免得视图下次挂上来又开一遍）。
    func consume(_ uid: String) {
        lock.lock()
        defer { lock.unlock() }
        if pendingUid == uid { pendingUid = nil }
    }
}
