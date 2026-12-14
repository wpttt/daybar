import SwiftUI

// 菜单栏左键弹出的待办列表。
//
// 分组规则与小组件快照（agent 侧的 BuildGroups）保持一致：
//   今日到期 —— 有截止时间、截止日就是今天、且还没过期
//   本周内   —— 截止日在今天之后 7 天内，或无截止但「最近完成」的软期限在 7 天内
//   待安排   —— 没有截止时间、软期限也在 7 天之后
// 勾选与打开都走 agent：tasks.toggleDone / 深链 daybar://task/<uid>。

struct MenuTaskList: View {
    @ObservedObject var client: DayBarClient

    /// 把工作台窗口叫到前面（由 StatusItemController 注入）。
    /// 弹层是独立的 SwiftUI 层级，拿不到 App 的 openWindow 环境，只能显式传。
    var onRevealMain: () -> Void = { }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            header
            Rectangle().fill(Palette.line).frame(height: 1)
            if groups.isEmpty {
                emptyState
            } else {
                list
            }
            Rectangle().fill(Palette.line).frame(height: 1)
            footer
        }
        .frame(width: 300)
        .background(Palette.bg)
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
                Text("\(pending.count)")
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
                ForEach(groups, id: \.title) { group in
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
        .frame(maxHeight: 360)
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
                    if let due = task.deadline {
                        Text(dueText(due, task.isOverdue))
                            .font(Palette.font(9.5))
                            .foregroundStyle(task.isOverdue ? Palette.red : Palette.text3)
                    }
                }
            }
            .buttonStyle(.plain)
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
            Text(pending.isEmpty ? "没有待办任务" : "没有到期的任务")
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
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 7)
    }

    // MARK: - 数据

    private struct Group {
        let title: String
        let tasks: [TaskDTO]
    }

    private var pending: [TaskDTO] {
        client.tasks.filter { !$0.isDone }
    }

    private var groups: [Group] {
        let cal = Calendar.current
        let today = cal.startOfDay(for: Date())
        let weekEnd = cal.date(byAdding: .day, value: 7, to: today) ?? today

        func day(_ ms: Int64?) -> Date? {
            guard let ms else { return nil }
            return cal.startOfDay(for: Date(timeIntervalSince1970: Double(ms) / 1000))
        }

        var todayTasks: [TaskDTO] = []
        var weekTasks: [TaskDTO] = []
        var recentTasks: [TaskDTO] = []

        for t in pending {
            let due = day(t.dueAt)
            let soft = day(t.softDue)
            if t.hasDeadline, let due {
                if due == today {
                    if !t.isOverdue { todayTasks.append(t) }
                } else if due > today && due <= weekEnd {
                    weekTasks.append(t)
                }
            } else if !t.hasDeadline {
                if let soft, soft <= weekEnd {
                    weekTasks.append(t)
                } else {
                    recentTasks.append(t)
                }
            }
        }

        var result: [Group] = []
        if !todayTasks.isEmpty { result.append(Group(title: "今日到期", tasks: todayTasks)) }
        if !weekTasks.isEmpty { result.append(Group(title: "本周内", tasks: weekTasks)) }
        if !recentTasks.isEmpty { result.append(Group(title: "待安排", tasks: recentTasks)) }
        return result
    }

    // MARK: - 交互

    private func openTask(_ task: TaskDTO) {
        onRevealMain()
        // 窗口刚叫出来，编辑器还没挂上，通知要稍后再发；重试几次以防窗口开得慢。
        var attempts = 0
        func post() {
            NotificationCenter.default.post(name: .dayBarOpenTask, object: task.uid)
            attempts += 1
            if attempts < 6 {
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.2) { post() }
            }
        }
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.2) { post() }
    }

    private func dueText(_ due: Date, _ overdue: Bool) -> String {
        let cal = Calendar.current
        let time = due.formatted(date: .omitted, time: .shortened)
        if cal.isDateInToday(due) { return overdue ? "已过期 \(time)" : time }
        if cal.isDateInTomorrow(due) { return "明天 \(time)" }
        return due.formatted(.dateTime.month(.abbreviated).day())
    }
}
