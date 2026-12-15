import SwiftUI

// 「全部任务」清单（对齐 Windows 端 AllTasksPage）。
//
// 数据全部来自 `DayBarClient.tasks`，界面只做展示；勾选/展开等交互写操作的最终
// 落库由 C# 端 agent 完成（`tasks.toggleDone` / `tasks.toggleSubtask`）。
//
// 排序规则与 Windows 端一致：
//   未完成在前 → 优先级高在前 → 有截止时间的在前 → 截止时间由近到远。

struct AllTasksView: View {
    @ObservedObject var client: DayBarClient
    /// 分类筛选：「全部」或「工作」/「学习」/「生活」/「个人」
    @Binding var filterCategory: String
    /// 是否显示已完成
    @Binding var showDone: Bool
    /// 点击任务行打开编辑器
    var onEditTask: (TaskDTO) -> Void

    /// 已展开子任务的任务 id。按 task.id 记，任务列表重新加载后展开状态不丢。
    @State private var expandedIds: Set<Int64> = []

    static let categoryOptions = ["全部", "工作", "学习", "生活", "个人"]

    init(client: DayBarClient,
         filterCategory: Binding<String>,
         showDone: Binding<Bool>,
         onEditTask: @escaping (TaskDTO) -> Void) {
        self._client = ObservedObject(wrappedValue: client)
        self._filterCategory = filterCategory
        self._showDone = showDone
        self.onEditTask = onEditTask
    }

    var body: some View {
        VStack(spacing: 0) {
            toolbar
            Rectangle().fill(Palette.line).frame(height: 1)
            if visibleTasks.isEmpty {
                emptyState
            } else {
                taskList
            }
        }
        .background(Palette.bg)
    }

    // MARK: 工具条

    private var toolbar: some View {
        HStack(spacing: 12) {
            categoryFilter
            Toggle("显示已完成", isOn: $showDone)
                .toggleStyle(.switch)
                .font(Palette.font(11))
                .foregroundStyle(Palette.text2)

            Spacer(minLength: 8)

            Text("共 \(visibleTasks.count) 项")
                .font(Palette.font(11))
                .foregroundStyle(Palette.text3)
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 8)
    }

    /// 分类筛选。
    ///
    /// 原来用系统 segmented Picker，只有文字；新用户看到列表里的蓝点/绿点/红点
    /// 不知道对应哪个分类。现在每个按钮前面带一个同色的圆点，
    /// 「全部」用中性灰点，跟下面列表里的圆点一一对应。
    private var categoryFilter: some View {
        HStack(spacing: 3) {
            ForEach(Self.categoryOptions, id: \.self) { name in
                let active = filterCategory == name
                Button {
                    filterCategory = name
                } label: {
                    HStack(spacing: 5) {
                        Circle()
                            .fill(name == "全部" ? Palette.text3 : Palette.category(name))
                            .frame(width: 8, height: 8)
                        Text(name)
                            .font(Palette.font(11.5, weight: active ? .semibold : .regular))
                            .foregroundStyle(active ? Palette.text : Palette.text2)
                    }
                    .padding(.horizontal, 9)
                    .padding(.vertical, 4)
                    .background(
                        RoundedRectangle(cornerRadius: 6, style: .continuous)
                            .fill(active ? Palette.accent.opacity(0.14) : Color.clear)
                    )
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .focusEffectDisabled()
                .help(name == "全部" ? "显示全部分类" : "只看「\(name)」分类")
            }
        }
        .padding(2)
        .background(
            RoundedRectangle(cornerRadius: 8, style: .continuous)
                .fill(Palette.grayLight)
        )
    }

    // MARK: 列表

    private var taskList: some View {
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 0) {
                ForEach(visibleTasks) { task in
                    AllTasksRow(
                        task: task,
                        isExpanded: expandedIds.contains(task.id),
                        onToggleDone: {
                            Task { @MainActor in await client.toggleDone(task) }
                        },
                        onToggleExpand: {
                            toggleExpanded(task.id)
                        },
                        onToggleSubtask: { subtaskId in
                            Task { @MainActor in
                                await client.toggleSubtask(taskId: task.id, subtaskId: subtaskId)
                            }
                        },
                        onOpen: {
                            onEditTask(task)
                        }
                    )
                    Rectangle()
                        .fill(Palette.line)
                        .frame(height: 1)
                        .padding(.leading, 12)
                }
            }
        }
    }

    private var emptyState: some View {
        VStack(spacing: 8) {
            Image(systemName: "tray")
                .font(Palette.font(24, weight: .light))
                .foregroundStyle(Palette.text3)
            Text(emptyMessage)
                .font(Palette.font(12))
                .foregroundStyle(Palette.text3)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .padding(24)
    }

    private var emptyMessage: String {
        if client.tasks.isEmpty { return "还没有任务，先添加一条吧" }
        let hasDone = client.tasks.contains { $0.isDone }
        if !showDone && hasDone { return "没有待办任务，休息一下" }
        if filterCategory != "全部" { return "「\(filterCategory)」分类下没有任务" }
        return "没有符合条件的任务"
    }

    // MARK: 筛选与排序

    private var visibleTasks: [TaskDTO] {
        let filtered = client.tasks.filter { task in
            let matchCategory = (filterCategory == "全部" || task.category == filterCategory)
            let matchDone = showDone || !task.isDone
            return matchCategory && matchDone
        }
        return filtered.sorted(by: Self.orderedBefore)
    }

    /// 未完成在前 → 优先级高在前 → 有截止时间在前 → 截止时间由近到远。
    static func orderedBefore(_ a: TaskDTO, _ b: TaskDTO) -> Bool {
        if a.isDone != b.isDone { return !a.isDone }
        if a.priority != b.priority { return a.priority < b.priority }
        let aDue = a.deadline
        let bDue = b.deadline
        if (aDue != nil) != (bDue != nil) { return aDue != nil }
        if let aDue, let bDue, aDue != bDue { return aDue < bDue }
        return a.id < b.id
    }

    private func toggleExpanded(_ id: Int64) {
        if expandedIds.contains(id) {
            expandedIds.remove(id)
        } else {
            expandedIds.insert(id)
        }
    }
}

// MARK: - 单行

private struct AllTasksRow: View {
    let task: TaskDTO
    let isExpanded: Bool
    var onToggleDone: () -> Void
    var onToggleExpand: () -> Void
    var onToggleSubtask: (Int64) -> Void
    var onOpen: () -> Void

    @State private var hovering = false

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(alignment: .top, spacing: 8) {
                DoneCheckbox(isDone: task.isDone, onToggle: onToggleDone)
                    .padding(.top, 1)
                expandButton
                mainContent
                Spacer(minLength: 0)
            }
            if isExpanded && !task.subtasks.isEmpty {
                subtaskList
            }
        }
        .padding(.horizontal, 10)
        .padding(.vertical, 7)
        .background(hovering ? Palette.hover : Color.clear)
        .onHover { hovering = $0 }
    }

    /// 「▶ 2 / ▼ 2」：无子任务时留同宽占位，保证标题左边缘对齐。
    @ViewBuilder
    private var expandButton: some View {
        if task.subtasks.isEmpty {
            Color.clear.frame(width: 18, height: 14)
        } else {
            Button(action: onToggleExpand) {
                HStack(spacing: 2) {
                    Image(systemName: isExpanded ? "chevron.down" : "chevron.right")
                        .font(Palette.font(8, weight: .bold))
                    Text("\(task.subtasks.count)")
                        .font(Palette.font(10))
                }
                .foregroundStyle(Palette.text3)
                .frame(width: 18, height: 14, alignment: .leading)
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .help(isExpanded ? "收起子任务" : "展开子任务")
        }
    }

    private var mainContent: some View {
        VStack(alignment: .leading, spacing: 3) {
            HStack(spacing: 6) {
                Text(task.title)
                    .font(Palette.font(12, weight: task.isDone ? .regular : .medium))
                    .foregroundStyle(task.isDone ? Palette.text3 : Palette.text)
                    .strikethrough(task.isDone, color: Palette.text3)
                    .lineLimit(2)
                    .multilineTextAlignment(.leading)
                CategoryDot(category: task.category, size: 7)
                PriorityLabel(priority: task.priority)
            }
            metaRow
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .contentShape(Rectangle())
        .onTapGesture(perform: onOpen)
    }

    private var metaRow: some View {
        HStack(spacing: 10) {
            if let project = task.project,
               !project.trimmingCharacters(in: .whitespaces).isEmpty {
                HStack(spacing: 3) {
                    Image(systemName: "folder")
                        .font(Palette.font(9))
                    Text(project)
                        .font(Palette.font(10))
                        .lineLimit(1)
                }
                .foregroundStyle(Palette.text3)
            }

            HStack(spacing: 3) {
                Image(systemName: task.isOverdue ? "exclamationmark.circle" : "clock")
                    .font(Palette.font(9))
                Text(deadlineText)
                    .font(Palette.font(10))
            }
            .foregroundStyle(deadlineColor)

            if !task.subtasks.isEmpty {
                progressView
            }

            Spacer(minLength: 0)
        }
    }

    private var deadlineText: String {
        guard task.hasDeadline, let due = task.deadline else { return "无期限" }
        return TaskTime.deadline(due)
    }

    private var deadlineColor: Color {
        if task.isDone { return Palette.text3 }
        return task.isOverdue ? Palette.red : Palette.text3
    }

    /// 子任务进度：细条 + 百分比。
    private var progressView: some View {
        HStack(spacing: 4) {
            ZStack(alignment: .leading) {
                Capsule()
                    .fill(Palette.grayLight)
                    .frame(width: 36, height: 3)
                Capsule()
                    .fill(Palette.accent)
                    .frame(width: 36 * CGFloat(task.progress), height: 3)
            }
            Text("\(Int((task.progress * 100).rounded()))%")
                .font(Palette.font(10))
                .foregroundStyle(Palette.text3)
        }
    }

    private var subtaskList: some View {
        VStack(alignment: .leading, spacing: 3) {
            ForEach(task.subtasks) { sub in
                HStack(spacing: 6) {
                    DoneCheckbox(isDone: sub.isDone) {
                        onToggleSubtask(sub.id)
                    }
                    Text(sub.title)
                        .font(Palette.font(11))
                        .foregroundStyle(sub.isDone ? Palette.text3 : Palette.text2)
                        .strikethrough(sub.isDone, color: Palette.text3)
                        .lineLimit(1)
                    Spacer(minLength: 0)
                }
            }
        }
        .padding(.leading, 34)
        .padding(.top, 2)
    }
}

// MARK: - 时间文案

private enum TaskTime {
    static let clock = formatter("HH:mm")
    static let short = formatter("M月d日 HH:mm")
    static let full = formatter("yyyy年M月d日 HH:mm")

    private static func formatter(_ format: String) -> DateFormatter {
        let f = DateFormatter()
        f.locale = Locale(identifier: "zh_CN")
        f.dateFormat = format
        return f
    }

    /// 截止时间的相对写法：今天/明天/昨天 + 时刻，更远的日期给月日。
    static func deadline(_ date: Date) -> String {
        let cal = Calendar.current
        if cal.isDateInToday(date) { return "今天 " + clock.string(from: date) }
        if cal.isDateInTomorrow(date) { return "明天 " + clock.string(from: date) }
        if cal.isDateInYesterday(date) { return "昨天 " + clock.string(from: date) }
        if cal.component(.year, from: date) == cal.component(.year, from: Date()) {
            return short.string(from: date)
        }
        return full.string(from: date)
    }
}
