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

/// 「已完成」页：按完成时刻倒序（最近做完的在最前），与 Windows 端一致。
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
            if done.isEmpty {
                VStack(spacing: 6) {
                    Image(systemName: "checkmark.circle")
                        .font(Palette.font(30))
                        .foregroundStyle(.tertiary)
                    Text("还没有完成的任务")
                        .foregroundStyle(.secondary)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                List(done) { t in
                    HStack(spacing: 10) {
                        DoneCheckbox(isDone: true) {
                            Task { await client.toggleDone(t) }
                        }
                        Text(t.title)
                            .strikethrough(true, color: .secondary)
                        CategoryDot(category: t.category)
                        PriorityLabel(priority: t.priority)
                        Spacer()
                        if let doneAt = Epoch.date(t.doneAt) {
                            Text(doneAt.formatted(date: .abbreviated, time: .shortened))
                                .font(.caption)
                                .foregroundStyle(.secondary)
                        }
                    }
                    .contentShape(Rectangle())
                    .onTapGesture { onEditTask(t) }
                }
                .listStyle(.inset)
            }
        }
        .background(Palette.bg)
    }

    private var header: some View {
        HStack {
            Text("已完成")
                .font(.title3.bold())
            Text("\(done.count) 项")
                .font(.caption)
                .foregroundStyle(.secondary)
            Spacer()
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 10)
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
