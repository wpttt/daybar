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
    /// 全局业务常量（分类表、优先级文案）：agent 连上后才有值，变了要重画。
    @ObservedObject private var meta = DayBarMeta.shared
    /// 分类筛选：「全部」或「工作」/「学习」/「生活」/「个人」
    @Binding var filterCategory: String
    /// 项目筛选：「全部」或某个项目名
    @Binding var filterProject: String
    /// 是否显示已完成
    @Binding var showDone: Bool
    /// 点击任务行打开编辑器
    var onEditTask: (TaskDTO) -> Void

    /// 已展开子任务的任务 id。按 task.id 记，任务列表重新加载后展开状态不丢。
    @State private var expandedIds: Set<Int64> = []

    /// 筛选排的「不限」哨兵值。
    ///
    /// 与 Core 的 `TaskQuery.Sorted` 约定一致：分类/项目传「全部」表示不限。
    /// **显示文字和哨兵值必须分开**：界面上写「全部分类」「全部项目」，
    /// 但传给 agent 的还得是「全部」——之前项目那排直接拿「全部项目」当值传，
    /// Core 当成真项目名去筛，点一下就把列表筛空了。
    static let allValue = "全部"

    /// 一个筛选项：值（传给 agent 的筛选条件）与显示用的文字。
    private struct FilterChip: Identifiable {
        let value: String
        let label: String
        var id: String { value }
    }

    /// 分类筛选项：不限 + agent 给出的分类列表。
    /// 分类表只有一份来源（Core 的 DayBarMeta，经 meta.get 下发）。
    ///
    /// 「不限」这一项显示成「全部分类」，跟下面项目那排的「全部项目」配成一对，
    /// 两行各管各的，一看就懂。
    private static var categoryOptions: [FilterChip] {
        [FilterChip(value: allValue, label: "全部分类")]
            + DayBarMeta.shared.categories.map { FilterChip(value: $0, label: $0) }
    }

    init(client: DayBarClient,
         filterCategory: Binding<String>,
         filterProject: Binding<String>,
         showDone: Binding<Bool>,
         onEditTask: @escaping (TaskDTO) -> Void) {
        self._client = ObservedObject(wrappedValue: client)
        self._filterCategory = filterCategory
        self._filterProject = filterProject
        self._showDone = showDone
        self.onEditTask = onEditTask
    }

    var body: some View {
        VStack(spacing: 0) {
            toolbar
            if hasProjects {
                projectFilter
            }
            Rectangle().fill(Palette.line).frame(height: 1)
                .padding(.horizontal, PageMetrics.listInset)
            if visibleTasks.isEmpty {
                emptyState
            } else {
                taskList
            }
        }
        .background(Palette.bg)
        // 排序结果由 agent 算（tasks.sorted），筛选条件变了要重新拉。
        .onChange(of: filterCategory) { _, _ in Task { await refreshSorted() } }
        .onChange(of: filterProject) { _, _ in Task { await refreshSorted() } }
        .onChange(of: showDone) { _, _ in Task { await refreshSorted() } }
        .task {
            await refreshSorted()
        }
    }

    private func refreshSorted() async {
        await client.reloadSorted(category: filterCategory,
                                  project: filterProject,
                                  includeDone: showDone)
    }

    // MARK: 工具条

    private var toolbar: some View {
        HStack(spacing: 12) {
            categoryFilter
            Spacer(minLength: 8)
            // 「显示已完成」在这一行的最右端；计数在它下面——
            // 有项目筛选排时计数在那一排的最右端（见 projectFilter），没有就挂在这里。
            VStack(alignment: .trailing, spacing: 3) {
                Toggle("显示已完成", isOn: $showDone)
                    .toggleStyle(.switch)
                    .font(Palette.font(11))
                    .foregroundStyle(Palette.text2)
                if !hasProjects { countText }
            }
        }
        // 列表页左右留白一致：右端给覆盖式滚动条留位，左端同步右移对齐。
        .padding(.horizontal, PageMetrics.listInset)
        .padding(.top, PageMetrics.inset)
        .padding(.bottom, 8)
    }

    /// 列表条数。用 verbatim：整数走 LocalizedStringKey 会被按 locale 加千分位。
    private var countText: some View {
        Text(verbatim: "共 \(visibleTasks.count) 项")
            .font(Palette.font(11))
            .foregroundStyle(Palette.text3)
    }

    /// 项目筛选项：不限 + 全部任务里用过的项目名（去空白、去重、按名字排序）。
    ///
    /// 与分类是**二选一**：一条任务只属于一个项目，项目本身已经说明了分类，
    /// 所以选中一边时另一边自动回到「不限」（见下面的两个按钮）。
    private var projectOptions: [FilterChip] {
        var seen = Set<String>()
        var result: [FilterChip] = []
        for t in client.tasks {
            guard let p = t.project?.trimmingCharacters(in: .whitespacesAndNewlines),
                  !p.isEmpty, seen.insert(p).inserted else { continue }
            result.append(FilterChip(value: p, label: p))
        }
        return [FilterChip(value: Self.allValue, label: "全部项目")]
            + result.sorted { $0.value < $1.value }
    }

    /// 有任务填过项目时才显示项目筛选排；没有项目可筛就不占地方。
    private var hasProjects: Bool {
        client.tasks.contains {
            !($0.project ?? "").trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
        }
    }

    /// 项目筛选排。
    ///
    /// 左对齐（跟上面的分类筛选排一样）：这一排是 VStack 里的直接子元素，
    /// 而 VStack 默认横向居中，不显式撑满的话整排 chip 会飘到中间去。
    ///
    /// 「全部项目」是「不限」，**不带图标**；具体项目前面带 folder 图标——
    /// 与分类那排「全部分类」不带圆点、具体分类带圆点是同一套规则。
    /// 「共 N 项」放在这一排的最右端（正好落在上面「显示已完成」开关的下方）。
    private var projectFilter: some View {
        HStack(spacing: 8) {
            HStack(spacing: 3) {
                ForEach(projectOptions) { chip in
                    let active = filterProject == chip.value
                    Button {
                        // 选了某个项目就清掉分类筛选（反过来也一样）：两边互斥。
                        filterProject = chip.value
                        if chip.value != Self.allValue { filterCategory = Self.allValue }
                    } label: {
                        HStack(spacing: 5) {
                            if chip.value != Self.allValue {
                                Image(systemName: "folder")
                                    .font(Palette.font(9))
                            }
                            Text(chip.label)
                                .font(Palette.font(11.5, weight: active ? .semibold : .regular))
                                .foregroundStyle(active ? Palette.text : Palette.text2)
                        }
                        .padding(.horizontal, 9)
                        .padding(.vertical, 4)
                        .background(
                            RoundedRectangle(cornerRadius: 6, style: .continuous)
                                .fill(active ? Palette.scheme.opacity(0.14) : Color.clear)
                        )
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .focusEffectDisabled()
                    .help(chip.value == Self.allValue ? "显示全部项目" : "只看「\(chip.label)」项目")
                }
            }
            .padding(2)
            .background(
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .fill(Palette.grayLight)
            )

            Spacer(minLength: 8)
            countText
        }
        // 撑满一行并靠左：这一排是 VStack 的子元素，默认会被横向居中。
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(.horizontal, PageMetrics.listInset)
        .padding(.bottom, 8)
    }

    /// 分类筛选。
    ///
    /// 原来用系统 segmented Picker，只有文字；新用户看到列表里的蓝点/绿点/红点
    /// 不知道对应哪个分类。现在每个分类按钮前面带一个同色的圆点，
    /// 跟下面列表里的圆点一一对应。
    ///
    /// 「全部分类」是「不限」，不是某个分类，所以**不带圆点**
    /// （与 Windows 端一致：一个没有对应颜色的项不该有颜色标记）。
    private var categoryFilter: some View {
        HStack(spacing: 3) {
            ForEach(Self.categoryOptions) { chip in
                let active = filterCategory == chip.value
                Button {
                    filterCategory = chip.value
                    // 选了某个分类就清掉项目筛选（反过来也一样）：两边互斥。
                    if chip.value != Self.allValue { filterProject = Self.allValue }
                } label: {
                    HStack(spacing: 5) {
                        if chip.value != Self.allValue {
                            Circle()
                                .fill(Palette.category(chip.value))
                                .frame(width: 8, height: 8)
                        }
                        Text(chip.label)
                            .font(Palette.font(11.5, weight: active ? .semibold : .regular))
                            .foregroundStyle(active ? Palette.text : Palette.text2)
                    }
                    .padding(.horizontal, 9)
                    .padding(.vertical, 4)
                    .background(
                        RoundedRectangle(cornerRadius: 6, style: .continuous)
                            .fill(active ? Palette.scheme.opacity(0.14) : Color.clear)
                    )
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .focusEffectDisabled()
                .help(chip.value == Self.allValue ? "显示全部分类" : "只看「\(chip.label)」分类")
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
                        .padding(.horizontal, PageMetrics.listInset)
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
        // 有没有已完成的任务：由 agent 算好的计数直接看，不用再扫一遍全部任务。
        let hasDone = client.stats.doneCount > 0
        if !showDone && hasDone { return "没有待办任务，休息一下" }
        if filterProject != Self.allValue { return "「\(filterProject)」项目下没有任务" }
        if filterCategory != Self.allValue { return "「\(filterCategory)」分类下没有任务" }
        return "没有符合条件的任务"
    }

    // MARK: 筛选与排序

    /// 列表内容：由 agent 按当前筛选条件排好序（tasks.sorted）。
    /// 排序规则在 Core 的 TaskQuery.Sorted 里，Swift 侧不再自己排一遍。
    private var visibleTasks: [TaskDTO] {
        client.sortedTasks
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

    /// 勾选圆圈两侧的留白。
    ///
    /// 与「已完成」页共用同一个值（`RowMetrics.checkGap`）：两个页面的勾选圈
    /// 必须在同一条竖线上，否则来回切换视图会看到勾选圈左右跳。
    private static let checkGap = RowMetrics.checkGap
    /// 勾选圆圈自身的宽度（`DoneCheckbox` 用 13pt 字号画 systemName 圆圈）。
    private static let checkboxSize = RowMetrics.checkboxSize

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(alignment: .top, spacing: Self.checkGap) {
                DoneCheckbox(isDone: task.isDone, onToggle: onToggleDone)
                    .padding(.top, 1)
                mainContent
                Spacer(minLength: 0)
            }
            if isExpanded && !task.subtasks.isEmpty {
                subtaskList
            }
        }
        .padding(.vertical, 7)
        .frame(maxWidth: .infinity, alignment: .leading)
        // hover 底色与行内容同宽：左右都由外层 listInset 收边，两端留白相等。
        .background(hovering ? Palette.hover : Color.clear)
        .contentShape(Rectangle())
        .onHover { hovering = $0 }
        .padding(.horizontal, PageMetrics.listInset)
    }

    /// 「▶ 2」：子任务数量 + 展开/收起，跟在**标题后面**。
    ///
    /// 原来夹在勾选圆圈和标题之间，没子任务时还得放一个 18pt 透明占位，
    /// 各行标题左边缘才能对齐——代价是圆圈到标题永远多出 18pt，怎么调都不对称。
    /// 挪到标题后面：所有行标题前都没有元素，天然对齐，圆圈两侧留白才能相等。
    private var expandButton: some View {
        Button(action: onToggleExpand) {
            HStack(spacing: 2) {
                Image(systemName: isExpanded ? "chevron.down" : "chevron.right")
                    .font(Palette.font(8, weight: .bold))
                // verbatim：整数走 LocalizedStringKey 会被按 locale 加千分位。
                Text(verbatim: "\(task.subtasks.count)")
                    .font(Palette.font(10))
            }
            .foregroundStyle(Palette.text3)
            .padding(.vertical, 2)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .focusEffectDisabled()
        // 不参与压缩：标题再长也是标题自己换行/截断，按钮不能被挤没。
        .fixedSize()
        .help(isExpanded ? "收起子任务" : "展开子任务")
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
                if !task.subtasks.isEmpty { expandButton }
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
        if task.hasDeadline, let due = task.deadline {
            return TaskTime.deadline(due)
        }
        // 0.2.0：没有结束时间就是「仅起始」，不再写「无期限」——
        // 写清楚起始时刻，用户才知道它什么时候开始、什么时候会响。
        if let start = task.start {
            return "起始 · " + DayBarFormat.monthDayClock.string(from: start)
        }
        return "仅起始"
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
                    .fill(Palette.scheme)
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
        // 与上一行标题左边缘对齐：行左内边距 + 圆圈 + 圆圈到标题的间距。
        .padding(.leading, Self.checkGap + Self.checkboxSize + Self.checkGap)
        .padding(.top, 2)
    }
}

// MARK: - 时间文案

// 日期格式与文案统一走 DayBarFormat（唯一一处）。
private enum TaskTime {
    /// 截止时间的相对写法：今天/明天/昨天 + 时刻，更远的日期给月日。
    static func deadline(_ date: Date) -> String {
        DayBarFormat.deadlineText(date)
    }
}
