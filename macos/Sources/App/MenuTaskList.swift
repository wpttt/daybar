import SwiftUI

// 菜单栏左键弹出的待办列表。
//
// 分组由 agent 计算（tasks.grouped），规则在 Core 的 TaskQuery.Grouped 里，
// 与小组件快照、Windows 常驻条同一份实现（4.2.0 口径）：
//   今日到期 —— 有截止时间、截止日就是今天、且还没过期
//   本周内   —— 截止日在今天之后 7 天内
//   以后到期 —— 有截止时间、且在 7 天之后
//   待安排   —— 仅起始（没有截止时间），按起始时间排
//   逾期     —— 已过截止时刻（排在最后，与 Windows 常驻条一致）
// 勾选与打开都走 agent：tasks.toggleDone / 深链 daybar://task/<uid>。

struct MenuTaskList: View {
    @ObservedObject var client: DayBarClient

    /// 把工作台窗口叫到前面（由 StatusItemController 注入）。
    /// 弹层是独立的 SwiftUI 层级，拿不到 App 的 openWindow 环境，只能显式传。
    var onRevealMain: () -> Void = { }

    /// 打开某个任务（由 StatusItemController 注入）。
    /// 工作台窗口可能还没挂上，交给 App 代管——它会等窗口就绪再投递。
    var onOpenTask: (String) -> Void = { _ in }

    // MARK: - 尺寸

    /// 弹窗宽度。原 300 太宽，收到 3/4。
    private static let width: CGFloat = 225
    /// 最小高度 = 宽 × 1.2，最大高度 = 宽 × 2.5。
    private static let minHeight = width * 1.2
    private static let maxHeight = width * 2.5

    /// 头尾（标题条 + 两条分隔线 + 页脚）占的高度。
    /// 会随字号缩放——设置里放大字体后，行和页脚都会变高。
    private static var chromeHeight: CGFloat { 62 * Palette.fontScale }
    /// 单个任务行高度：11.5pt 字的行高 + 上下各 3pt padding（略留余量，别切掉最后一行）。
    private static var rowHeight: CGFloat { 15 * Palette.fontScale + 8 }
    /// 分组标题高度：10pt 字 + 上下 padding。
    private static var groupHeaderHeight: CGFloat { 13 * Palette.fontScale + 12 }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            header
            Rectangle().fill(Palette.line).frame(height: 1)
            if groups.isEmpty {
                emptyState
                    .frame(maxHeight: .infinity)
            } else {
                list
                    .frame(maxHeight: .infinity)
            }
            Rectangle().fill(Palette.line).frame(height: 1)
            footer
        }
        .frame(width: Self.width, height: panelHeight)
        // macOS 风格半透明：菜单弹层用材质，不要不透明的 Palette.bg，
        // 否则跟系统菜单（以及旁边的其他 App）不是一个观感。
        .background(.regularMaterial)
    }

    /// 弹层整体高度：按内容条数自适应，并夹在 [最小, 最大] 之间。
    private var panelHeight: CGFloat {
        let content = groups.reduce(CGFloat(0)) { sum, g in
            sum + Self.groupHeaderHeight + CGFloat(g.tasks.count) * Self.rowHeight
        }
        let raw = content + Self.chromeHeight
        return min(max(raw, Self.minHeight), Self.maxHeight)
    }

    // MARK: - 头

    private var header: some View {
        HStack(spacing: 6) {
            Image(systemName: "calendar")
                .font(Palette.font(11, weight: .medium))
                .foregroundStyle(Palette.accent)
            Text("待办")
                .font(Palette.font(12, weight: .semibold))
                .foregroundStyle(Palette.text)
            Spacer(minLength: 0)
            if !client.connected {
                Text("未连接")
                    .font(Palette.font(10))
                    .foregroundStyle(Palette.orange)
            } else {
                Text("\(pendingCount)")
                    .font(Palette.font(10, weight: .semibold))
                    .foregroundStyle(Palette.text3)
            }
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 8)
    }

    // MARK: - 列表

    private var list: some View {
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 0) {
                ForEach(groups) { group in
                    Text(group.title)
                        .font(Palette.font(10, weight: .semibold))
                        .foregroundStyle(Palette.text3)
                        .padding(.horizontal, 12)
                        .padding(.top, 8)
                        .padding(.bottom, 2)

                    ForEach(group.tasks) { task in
                        row(task)
                    }
                }
            }
            .padding(.bottom, 4)
        }
    }

    private func row(_ task: TaskDTO) -> some View {
        HStack(spacing: 6) {
            DoneCheckbox(isDone: task.isDone) {
                Task { await client.toggleDone(task) }
            }
            Button {
                openTask(task)
            } label: {
                HStack(spacing: 4) {
                    Text(task.title)
                        .font(Palette.font(11.5, weight: task.isDone ? .regular : .medium))
                        .foregroundStyle(task.isDone ? Palette.text3 : Palette.text)
                        .strikethrough(task.isDone, color: Palette.text3)
                        .lineLimit(1)
                    Spacer(minLength: 4)
                    // 4.2.0：仅起始的任务没有截止时间，但要让人看得见它的起始时刻，
                    // 否则菜单栏里这一条只有标题、完全没有时间信息。
                    if task.hasDeadline, let due = task.deadline {
                        Text(dueText(due, task.isOverdue))
                            .font(Palette.font(9.5))
                            .foregroundStyle(task.isOverdue ? Palette.red : Palette.text3)
                    } else if let start = task.start {
                        Text(startText(start))
                            .font(Palette.font(9.5))
                            .foregroundStyle(Palette.text3)
                    }
                }
            }
            .buttonStyle(.plain)
            .focusEffectDisabled()
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 3)
    }

    // MARK: - 空态与页脚

    private var emptyState: some View {
        VStack(spacing: 4) {
            Image(systemName: "checkmark.circle")
                .font(Palette.font(18))
                .foregroundStyle(Palette.green)
            Text(pendingCount == 0 ? "没有待办任务" : "没有到期的任务")
                .font(Palette.font(11))
                .foregroundStyle(Palette.text3)
        }
        .frame(maxWidth: .infinity)
        .padding(.vertical, 22)
    }

    private var footer: some View {
        HStack(spacing: 8) {
            Button {
                onRevealMain()
            } label: {
                HStack(spacing: 4) {
                    Image(systemName: "macwindow")
                        .font(Palette.font(9.5))
                    Text("打开工作台")
                        .font(Palette.font(10.5))
                }
                .foregroundStyle(Palette.accent)
            }
            .buttonStyle(.plain)
            .focusEffectDisabled()
            Spacer(minLength: 0)
            Button {
                NotificationCenter.default.post(name: .dayBarQuickAdd, object: nil)
                onRevealMain()
            } label: {
                HStack(spacing: 4) {
                    Image(systemName: "plus")
                        .font(Palette.font(9.5))
                    Text("快速录入")
                        .font(Palette.font(10.5))
                }
                .foregroundStyle(Palette.accent)
            }
            .buttonStyle(.plain)
            .focusEffectDisabled()
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 7)
    }

    // MARK: - 数据

    /// 未完成任务数：由 agent 算好（tasks.stats）。
    ///
    /// 以前这里是 `client.tasks.filter { !$0.isDone }` —— 为了在标题栏显示一个
    /// 数字，把全部任务过滤出一份数组，每重绘一次就白扫一遍。
    private var pendingCount: Int { client.stats.pendingCount }

    /// 分组：agent 算好的（tasks.grouped），空组直接不显示。
    private var groups: [TaskGroupDTO] {
        client.groups.filter { !$0.tasks.isEmpty }
    }

    // MARK: - 交互

    private func openTask(_ task: TaskDTO) {
        onRevealMain()
        // 事件驱动：窗口刚叫出来时视图还没挂上，直接发通知没人收，任务就丢了。
        // 所以交给 App 代管——它会等窗口就绪再投递。
        //
        // ⚠️ 以前这里是「每 200ms 重发一次通知、最多 6 次」：
        // 又慢又吵，窗口开得更慢时照丢（而且深链走的是另一条路，压根没这个兜底）。
        onOpenTask(task.uid)
    }

    private func dueText(_ due: Date, _ overdue: Bool) -> String {
        let cal = Calendar.current
        let time = due.formatted(date: .omitted, time: .shortened)
        if cal.isDateInToday(due) { return overdue ? "已过期 \(time)" : time }
        if cal.isDateInTomorrow(due) { return "明天 \(time)" }
        return due.formatted(.dateTime.month(.abbreviated).day())
    }

    /// 仅起始任务的起始时刻。
    ///
    /// 菜单栏只有 225pt 宽，放不下完整句子——末尾一个「起」字就能跟截止时间区分开。
    private func startText(_ start: Date) -> String {
        let cal = Calendar.current
        let time = start.formatted(date: .omitted, time: .shortened)
        if cal.isDateInToday(start) { return "\(time) 起" }
        if cal.isDateInTomorrow(start) { return "明天 \(time) 起" }
        return start.formatted(.dateTime.month(.abbreviated).day()) + " 起"
    }
}
