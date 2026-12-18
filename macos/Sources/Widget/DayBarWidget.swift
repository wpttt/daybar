import SwiftUI
import WidgetKit

// DayBar 桌面小组件。
//
// 数据来自 agent 写出的 widget-snapshot.json（沙盒容器目录，见 WidgetShared）。
// 小组件是纯展示：勾选按钮写命令给 agent 执行，点标题深链唤起主程序。

// MARK: - 时间线

struct DayBarEntry: TimelineEntry {
    let date: Date
    let snapshot: WidgetSnapshot?
}

struct DayBarProvider: TimelineProvider {
    func placeholder(in context: Context) -> DayBarEntry {
        DayBarEntry(date: .now, snapshot: nil)
    }

    func getSnapshot(in context: Context, completion: @escaping (DayBarEntry) -> Void) {
        completion(DayBarEntry(date: .now, snapshot: WidgetShared.loadSnapshot()))
    }

    func getTimeline(in context: Context, completion: @escaping (Timeline<DayBarEntry>) -> Void) {
        let entry = DayBarEntry(date: .now, snapshot: WidgetShared.loadSnapshot())
        // 刷新靠两条路：
        //   ① agent 检测到快照内容变了 → 广播 widget.changed → 主程序调
        //      WidgetCenter.reloadAllTimelines()（WidgetKit 只有 .app 进程能调）；
        //   ② 这里的 15 分钟兜底，主程序没在跑时也能刷新。
        let next = Calendar.current.date(byAdding: .minute, value: 15, to: .now) ?? .now.addingTimeInterval(900)
        completion(Timeline(entries: [entry], policy: .after(next)))
    }
}

// MARK: - 视图

struct DayBarWidgetView: View {
    let entry: DayBarEntry
    @Environment(\.widgetFamily) private var envFamily

    /// 离线渲染（Tools/WidgetPreview.swift）时直接指定尺寸。
    /// widgetFamily 是只读环境变量，注入不进去，所以走这个口子。
    var familyOverride: WidgetFamily? = nil

    private var family: WidgetFamily { familyOverride ?? envFamily }

    private var groups: [WidgetGroup] { entry.snapshot?.groups ?? [] }

    private var pendingCount: Int {
        groups.filter { $0.key != "done" }.reduce(0) { $0 + $1.tasks.filter { !$0.isDone }.count }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            header

            if groups.isEmpty {
                emptyState
            } else {
                content
            }
        }
        .containerBackground(.fill.tertiary, for: .widget)
    }

    private var header: some View {
        HStack(spacing: 6) {
            Image(systemName: "calendar")
                .font(.system(size: 12, weight: .semibold))
                .foregroundStyle(.tint)
            Text("待办")
                .font(.system(size: 12, weight: .semibold))
            Spacer(minLength: 0)
            if pendingCount > 0 {
                Text("\(pendingCount)")
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(.secondary)
                    .padding(.horizontal, 5)
                    .padding(.vertical, 1)
                    .background(Capsule().fill(.quaternary))
            }
        }
    }

    @ViewBuilder
    private var content: some View {
        switch family {
        case .systemSmall:
            smallBody
        case .systemMedium:
            mediumBody
        default:
            largeBody
        }
    }

    // MARK: - 分组选取

    /// 展示优先级：逾期最靠前，其余与 Windows 常驻条一致。
    private static let order = ["overdue", "today", "week", "later", "recent", "done"]

    /// 展示用的一条分组（标题取快照里的，key 当 id）。
    private struct ShownGroup: Identifiable {
        let id: String
        let title: String
        let tasks: [WidgetTask]
    }

    /// 某个分组里未完成的任务。
    private func pendingTasks(_ key: String) -> [WidgetTask] {
        groups.first { $0.key == key }?.tasks.filter { !$0.isDone } ?? []
    }

    private func groupTitle(_ key: String) -> String {
        groups.first { $0.key == key }?.title ?? key
    }

    /// 按给定顺序取出有未完成任务的分组。
    private func nonEmptyGroups(_ keys: [String]) -> [ShownGroup] {
        keys.compactMap { key in
            let tasks = pendingTasks(key)
            guard !tasks.isEmpty else { return nil }
            return ShownGroup(id: key, title: groupTitle(key), tasks: tasks)
        }
    }

    // 小尺寸：逾期 / 今日到期 / 本周内里第一个有任务的分组，最多 3 条
    @ViewBuilder
    private var smallBody: some View {
        if let first = nonEmptyGroups(["overdue", "today", "week"]).first {
            VStack(alignment: .leading, spacing: 5) {
                Text(first.title).font(.system(size: 10)).foregroundStyle(.secondary)
                ForEach(first.tasks.prefix(3)) { task in TaskRow(task: task, compact: true) }
            }
        } else {
            emptyState
        }
    }

    // 中尺寸：逾期 / 今日到期 / 本周内里前两个有任务的分组，每组最多 2 条。
    // 中尺寸只有 155pt 高，每组最多放 2 条，再多就会被 WidgetKit 裁掉（底下的行会被切一半）。
    @ViewBuilder
    private var mediumBody: some View {
        let shown = Array(nonEmptyGroups(["overdue", "today", "week"]).prefix(2))
        VStack(alignment: .leading, spacing: 6) {
            ForEach(shown) { group in
                Text(group.title)
                    .font(.system(size: 10, weight: .semibold))
                    .foregroundStyle(.secondary)
                ForEach(group.tasks.prefix(2)) { task in TaskRow(task: task, compact: false) }
            }
            if shown.isEmpty { emptyState }
        }
    }

    // 大尺寸：六个分组按优先级全放，每组最多 3 条、「已完成」1 条；
    // 总行数不超过 10、组数不超过 5，否则最后一组会被裁掉。
    @ViewBuilder
    private var largeBody: some View {
        VStack(alignment: .leading, spacing: 7) {
            ForEach(largeGroups) { group in
                Text(group.title)
                    .font(.system(size: 10, weight: .semibold))
                    .foregroundStyle(.secondary)
                ForEach(group.tasks) { task in TaskRow(task: task, compact: false) }
            }
        }
    }

    private var largeGroups: [ShownGroup] {
        var result: [ShownGroup] = []
        var budget = 10
        for key in Self.order {
            guard result.count < 5, budget > 0 else { break }
            let all = groups.first { $0.key == key }?.tasks ?? []
            // 「已完成」组保留已完成的那条（可以取消勾选），其余组只列未完成
            let picked = key == "done"
                ? Array(all.prefix(1))
                : Array(all.filter { !$0.isDone }.prefix(3))
            guard !picked.isEmpty else { continue }
            let take = Array(picked.prefix(budget))
            result.append(ShownGroup(id: key, title: groupTitle(key), tasks: take))
            budget -= take.count
        }
        return result
    }

    private var emptyState: some View {
        VStack(alignment: .leading, spacing: 4) {
            Image(systemName: "checkmark.circle")
                .font(.system(size: 18))
                .foregroundStyle(.tertiary)
            Text("今天没有待办")
                .font(.system(size: 11))
                .foregroundStyle(.secondary)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
    }
}

// MARK: - 单条任务

struct TaskRow: View {
    let task: WidgetTask
    var compact: Bool = false

    var body: some View {
        HStack(spacing: 6) {
            Button(intent: ToggleDoneIntent(taskId: Int(task.id))) {
                Image(systemName: task.isDone ? "checkmark.circle.fill" : "circle")
                    .font(.system(size: compact ? 11 : 12))
                    .foregroundStyle(task.isDone ? Color.green : Color.secondary)
            }
            .buttonStyle(.plain)

            Link(destination: URL(string: "daybar://task/\(task.uid)")!) {
                HStack(spacing: 4) {
                    Text(task.title)
                        .font(.system(size: compact ? 11 : 12))
                        .lineLimit(1)
                        .strikethrough(task.isDone, color: .secondary)
                    Spacer(minLength: 0)
                    if task.hasDeadline, let due = task.due {
                        Text(due.formatted(date: .omitted, time: .shortened))
                            .font(.system(size: compact ? 9 : 10))
                            .foregroundStyle(task.isOverdue ? Color.red : Color.secondary)
                    }
                }
                .contentShape(Rectangle())
            }
        }
    }
}

// MARK: - Widget 声明

struct DayBarWidget: Widget {
    let kind = "DayBarWidget"

    var body: some WidgetConfiguration {
        StaticConfiguration(kind: kind, provider: DayBarProvider()) { entry in
            DayBarWidgetView(entry: entry)
        }
        .configurationDisplayName("DayBar 待办")
        .description("桌面上的待办清单：今日到期、本周内、待安排与已完成。")
        .supportedFamilies([.systemSmall, .systemMedium, .systemLarge])
    }
}
