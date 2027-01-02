import SwiftUI
import AppKit

// 工作台主窗口：左侧导航 + 右侧内容区。
// 导航项与 Windows 端一致：概览 / 日历 / 甘特图 / 全部任务 / 已完成 / 设置。

struct WorkbenchView: View {
    @ObservedObject var client: DayBarClient

    @State private var section: NavSection = .review
    /// 选中日一律取整到当天 0 点：日历里所有日期都是按天比对的，
    /// 带时分秒的话「今天下午」比「今天 0 点」大，当天任务一条都匹配不上。
    @State private var selectedDate = Calendar.current.startOfDay(for: Date())
    @State private var rangeStart = Date()
    @State private var filterCategory = AllTasksView.allValue
    @State private var filterProject = AllTasksView.allValue
    @State private var showDone = false

    @State private var editorTarget: EditorTarget?
    @State private var showQuickAdd = false
    @State private var showLogin = false

    /// 命名避开 SwiftUI 的 `Section` 视图，否则 List 里的 Section 会解析到本枚举。
    enum NavSection: String, CaseIterable, Identifiable {
        case review, calendar, gantt, all, done, settings
        var id: String { rawValue }

        var title: String {
            switch self {
            case .review: return "概览"
            case .calendar: return "日历"
            case .gantt: return "甘特图"
            case .all: return "全部任务"
            case .done: return "已完成"
            case .settings: return "设置"
            }
        }

        var icon: String {
            switch self {
            case .review: return "square.grid.2x2"
            case .calendar: return "calendar"
            case .gantt: return "chart.bar.doc.horizontal"
            case .all: return "list.bullet"
            case .done: return "checkmark.circle"
            case .settings: return "gearshape"
            }
        }
    }

    enum EditorTarget: Identifiable {
        case new(Date)
        case edit(TaskDTO)

        var id: String {
            switch self {
            case .new(let d): return "new-\(d.timeIntervalSince1970)"
            case .edit(let t): return "edit-\(t.uid.isEmpty ? String(t.id) : t.uid)"
            }
        }
    }

    var body: some View {
        NavigationSplitView {
            sidebar
        } detail: {
            content
        }
        .sheet(item: $editorTarget) { target in
            switch target {
            case .new(let date):
                TaskEditorView(client: client, task: nil, initialDate: date,
                               onSave: { save($0, isNew: true) },
                               onCancel: { editorTarget = nil },
                               onDelete: nil)
            case .edit(let task):
                TaskEditorView(client: client, task: task, initialDate: nil,
                               onSave: { save($0, isNew: false) },
                               onCancel: { editorTarget = nil },
                               onDelete: { t in
                                    Task { await client.removeTask(t) }
                                    editorTarget = nil
                                })
            }
        }
        .sheet(isPresented: $showQuickAdd) {
            QuickAddView(client: client) { showQuickAdd = false }
        }
        .sheet(isPresented: $showLogin) {
            LoginView(client: client) { showLogin = false }
        }
        .onReceive(NotificationCenter.default.publisher(for: .dayBarQuickAdd)) { _ in
            showQuickAdd = true
        }
        .onReceive(NotificationCenter.default.publisher(for: .dayBarOpenTask)) { note in
            guard let uid = note.object as? String, !uid.isEmpty else { return }
            TaskOpener.shared.consume(uid)
            openTask(uid: uid)
        }
        .onAppear {
            // 视图挂上来之前来的请求（深链 / 菜单栏点任务）：
            // 那会儿没人收通知，现在补开。
            if let uid = TaskOpener.shared.takePending() {
                openTask(uid: uid)
            }
        }
        .overlay(alignment: .bottom) {
            if !client.connected {
                ConnectionBanner()
            }
        }
    }

    /// 打开某个任务。
    ///
    /// 任务可能还不在 client.tasks 里（刚连上、或刚同步过来）：
    /// 先在列表里找，找不到就重新拉一遍再找。
    private func openTask(uid: String) {
        if let t = client.tasks.first(where: { $0.uid == uid }) {
            editorTarget = .edit(t)
            return
        }
        Task {
            await client.reloadTasks()
            if let t = client.tasks.first(where: { $0.uid == uid }) {
                editorTarget = .edit(t)
            }
        }
    }

    // MARK: - 侧栏

    private var sidebar: some View {
        List(selection: $section) {
            Section {
                ForEach(NavSection.allCases) { s in
                    Label {
                        Text(s.title)
                    } icon: {
                        Image(systemName: s.icon)
                    }
                    .tag(s)
                }
            }
            footer: {
                SyncBadge(status: client.syncStatus)
            }
        }
        .listStyle(.sidebar)
        .navigationSplitViewColumnWidth(min: 168, ideal: 176, max: 220)
    }

    // MARK: - 内容区

    @ViewBuilder
    private var content: some View {
        switch section {
        case .calendar:
            CalendarMonthView(client: client,
                              selectedDate: $selectedDate,
                              onCreateTask: { editorTarget = .new($0) },
                              onEditTask: { editorTarget = .edit($0) })
        case .gantt:
            GanttChartView(client: client, rangeStart: $rangeStart,
                           onEditTask: { editorTarget = .edit($0) })
        case .all:
            AllTasksView(client: client,
                         filterCategory: $filterCategory,
                         filterProject: $filterProject,
                         showDone: $showDone,
                         onEditTask: { editorTarget = .edit($0) })
        case .done:
            DoneListView(client: client, onEditTask: { editorTarget = .edit($0) })
        case .review:
            OverviewView(client: client,
                         onPickDate: { day in
                             // 热力图点某一天 → 跳到日历并选中那天。
                             // CalendarView 监听 selectedDate 的变化，会自己把月份同步过去。
                             selectedDate = Calendar.current.startOfDay(for: day)
                             section = .calendar
                         },
                         onEditTask: { editorTarget = .edit($0) })
        case .settings:
            SettingsView(client: client)
        }
    }

    // MARK: - 保存

    private func save(_ task: TaskDTO, isNew: Bool) {
        Task {
            if isNew {
                await client.addTask(task)
            } else {
                await client.updateTask(task)
            }
        }
        editorTarget = nil
    }
}

// MARK: - 已完成列表

/// 「已完成」页：按完成时刻倒序（最近做完的在最前），与 Windows 端 DonePage 一致。
///
/// 版式跟「全部任务」是同一套（自己画的扁平行 + 1px 分隔线），不用系统 `List`：
/// 系统 List 的行自带内缩与圆角选中底，行与行之间还夹着它自己的间距，
/// 十几条已完成任务挤在一起就是「太密」。这里每行给足上下留白，
/// 时间统一靠右对齐，扫一眼就能看出「什么时候做完的」。
struct DoneListView: View {
    @ObservedObject var client: DayBarClient
    var onEditTask: (TaskDTO) -> Void

    /// 已完成列表：由 agent 算好并排好序（tasks.stats，规则在 Core 的 TaskStats 里）。
    ///
    /// 以前这里在 body 里现算：过滤一遍 + 排序一遍，每重绘一次就重算一次。
    private var done: [TaskDTO] { client.stats.done }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            header
            Rectangle().fill(Palette.line).frame(height: 1)
                .padding(.horizontal, PageMetrics.listInset)
            if done.isEmpty {
                emptyState
            } else {
                list
            }
        }
        .background(Palette.bg)
    }

    /// 顶部工具行：没有大标题后，用一行辅助文字 + 计数开场，
    /// 与「全部任务」的工具行同高同边距（左 16、上 16）。
    private var header: some View {
        HStack(spacing: 8) {
            Text("最近完成的在前")
                .font(Palette.font(11))
                .foregroundStyle(Palette.text3)
            Spacer(minLength: 0)
            // verbatim：整数走 LocalizedStringKey 会被按 locale 加千分位。
            Text(verbatim: "共 \(done.count) 项")
                .font(Palette.font(11))
                .foregroundStyle(Palette.text3)
        }
        // 列表页左右留白一致：右端给覆盖式滚动条留位，左端同步右移对齐。
        .padding(.horizontal, PageMetrics.listInset)
        .padding(.top, PageMetrics.inset)
        .padding(.bottom, 10)
    }

    private var emptyState: some View {
        VStack(spacing: 6) {
            Image(systemName: "checkmark.circle")
                .font(Palette.font(30, weight: .light))
                .foregroundStyle(Palette.text3)
            Text("还没有完成的任务")
                .font(Palette.font(12))
                .foregroundStyle(Palette.text3)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .padding(24)
    }

    private var list: some View {
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 0) {
                ForEach(done) { t in
                    DoneRow(task: t) {
                        Task { await client.toggleDone(t) }
                    } onOpen: {
                        onEditTask(t)
                    }
                    Rectangle()
                        .fill(Palette.line)
                        .frame(height: 1)
                        .padding(.horizontal, PageMetrics.listInset)
                }
            }
        }
    }
}

/// 已完成列表的单行：勾选框（取消完成）→ 标题 → 项目 → 分类圆点 → 优先级 → 完成时间。
///
/// 标题用 `Palette.text` 而不是变灰的次级色：已完成靠删除线表达，
/// 再把字调灰会跟「未读/禁用」混淆，一屏里最该看得清的就是「我做过什么」。
///
/// 项目名用浅色（`Palette.text3`）跟标题区分开：它是补充信息，
/// 不该跟「我做过什么」抢第一眼。没有项目的行不占位，各行标题依然左对齐。
private struct DoneRow: View {
    let task: TaskDTO
    var onToggleDone: () -> Void
    var onOpen: () -> Void

    @State private var hovering = false

    var body: some View {
        // 间距与左内边距都走 RowMetrics：与「全部任务」共用同一套数，
        // 两页的勾选圈落在同一条竖线上。
        HStack(spacing: RowMetrics.checkGap) {
            DoneCheckbox(isDone: true, onToggle: onToggleDone)
            Text(task.title)
                .font(Palette.font(12))
                .foregroundStyle(Palette.text)
                .strikethrough(true, color: Palette.text3)
                .lineLimit(1)
                .truncationMode(.tail)
            if let project = task.project?.trimmingCharacters(in: .whitespacesAndNewlines),
               !project.isEmpty {
                HStack(spacing: 3) {
                    Image(systemName: "folder")
                        .font(Palette.font(9))
                    Text(project)
                        .font(Palette.font(10))
                        .lineLimit(1)
                }
                .foregroundStyle(Palette.text3)
            }
            CategoryDot(category: task.category, size: 8)
            PriorityLabel(priority: task.priority)
            Spacer(minLength: 8)
            Text(doneText)
                .font(Palette.font(11))
                .foregroundStyle(Palette.text3)
                .lineLimit(1)
                .fixedSize()
        }
        .padding(.vertical, 8)
        .frame(maxWidth: .infinity, alignment: .leading)
        // hover 底色与行内容同宽：左右都由外层 listInset 收边，两端留白相等。
        .background(hovering ? Palette.hover : Color.clear)
        .contentShape(Rectangle())
        .onHover { hovering = $0 }
        .onTapGesture(perform: onOpen)
        .padding(.horizontal, PageMetrics.listInset)
    }

    /// 完成时刻：「M月d日 HH:mm」，与 Windows 端 DoneText 同格式；没有时间戳就显示「—」。
    private var doneText: String {
        guard let doneAt = Epoch.date(task.doneAt) else { return "—" }
        return DayBarFormat.stamp.string(from: doneAt)
    }
}

// MARK: - 同步状态角标

struct SyncBadge: View {
    let status: SyncStatusDTO

    var body: some View {
        HStack(spacing: 6) {
            Image(systemName: icon)
                .font(Palette.font(10))
            Text(label)
                .font(Palette.font(11))
        }
        .foregroundStyle(.secondary)
        .padding(.vertical, 4)
    }

    private var icon: String {
        if status.authExpired { return "person.crop.circle.badge.exclamationmark" }
        switch status.state {
        case "idle": return "checkmark.icloud"
        case "syncing": return "arrow.triangle.2.circlepath"
        case "offline": return "icloud.slash"
        case "error": return "exclamationmark.triangle"
        default: return "icloud"
        }
    }

    private var label: String {
        if status.authExpired { return "登录已过期" }
        switch status.state {
        case "idle": return "已同步"
        case "syncing": return "同步中"
        case "offline": return "离线"
        case "error": return "同步出错"
        default: return "未登录"
        }
    }
}

// MARK: - 未连接提示

struct ConnectionBanner: View {
    var body: some View {
        HStack(spacing: 8) {
            Image(systemName: "bolt.horizontal.circle")
            Text("未连接到后台服务（daybar-agent）。任务与同步暂不可用。")
                .font(.caption)
        }
        .padding(.horizontal, 12)
        .padding(.vertical, 7)
        .background(.regularMaterial, in: Capsule())
        .overlay(Capsule().stroke(Palette.line, lineWidth: 1))
        .padding(.bottom, 14)
        .shadow(color: .black.opacity(0.12), radius: 6, y: 2)
    }
}
