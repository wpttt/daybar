import AppIntents
import WidgetKit

/// 「完成」按钮的意图。
///
/// AppIntent 在小组件进程里执行，因此它能直接写命令文件；
/// agent 轮询到命令后在本地库完成勾选，再刷新快照。
/// 小组件侧不碰 SQLite，也不含任何业务逻辑。
struct ToggleDoneIntent: AppIntent {
    static var title: LocalizedStringResource = "完成待办"
    static var description = IntentDescription("把一条待办标记为已完成")

    // AppIntents 只支持 Int，不支持 Int64 —— 用 Int 传（arm64 上就是 64 位）。
    @Parameter(title: "任务 ID")
    var taskId: Int

    init() {}

    init(taskId: Int) {
        self.taskId = taskId
    }

    func perform() async throws -> some IntentResult {
        WidgetShared.enqueue(WidgetCommand(op: "toggleDone", id: Int64(taskId), uid: nil))
        // 通知系统重新拉取时间线：快照更新后小组件内容会跟着变
        WidgetCenter.shared.reloadAllTimelines()
        return .result()
    }
}
