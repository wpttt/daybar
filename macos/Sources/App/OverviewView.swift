import SwiftUI

// 「概览」（对齐 Windows 端 OverviewPage，原「回顾与总结」）。
//
// 版式（自上而下）：
//   日期摘要 → 任务热力图（可左右切换年份）→ 时段选择 → KPI 三卡（点击定位到对应面板）
//   → 近 N 天完成柱状图 → 时间分布 + 项目统计（宽屏并排、窄屏竖排）
//   → 已完成 / 逾期 / 待办三面板（宽屏三列、窄屏竖排）。
//
// 顶部不放「概览」大标题：六个视图只有设置保留大标题（用户 2027-01-02 要求），
// 其余视图都以工具行 / 内容首行开头，切页时版面高度不跳。
//
// 数据分工（都在 agent 侧算好，Swift 只渲染，不重复实现业务判定）：
//   · 三面板任务列表 + 任务热力图每日计数 → tasks.overview（Core 的 OverviewStats）
//   · 柱状图 / 分类占比 / 项目统计   → tasks.stats  （Core 的 TaskStats）
// 两边用的是同一个统计时段，KPI 数字直接取面板条数，所以卡片与面板永远对得上。

struct OverviewView: View {
    @ObservedObject var client: DayBarClient
    /// 热力图点某一天 → 跳到日历并选中那天（由 WorkbenchView 注入）。
    var onPickDate: (Date) -> Void = { _ in }
    /// 点任务行 → 打开任务编辑器（由 WorkbenchView 注入）。
    var onEditTask: (TaskDTO) -> Void = { _ in }

    /// 三个任务面板（KPI 点击定位的目标）。
    enum PanelKind: String, Hashable {
        case done, overdue, pending
    }

    /// 统计时段（天）：0 = 全部时间。
    private var rangeDays: Int { client.overviewRangeDays }
    /// 三面板与任务热力图（tasks.overview）。
    private var overview: OverviewDTO { client.overview }
    /// 柱状图 / 分类 / 项目（tasks.stats，与 overview 用同一个时段）。
    private var stats: TaskStatsDTO { client.reviewStats }

    /// 被点亮的面板（KPI 定位后闪一下边框）。
    @State private var flash: PanelKind?
    @State private var flashToken = 0

    var body: some View {
        // 外层拿一次宽度：热力图的格子大小、柱状图的抽稀间隔、
        // 两栏 / 三栏的断点都用它算——省得每个子视图再套一层 GeometryReader。
        GeometryReader { geo in
            let content = max(0, geo.size.width - PageMetrics.inset * 2)   // 外层 padding × 2
            ScrollViewReader { proxy in
                ScrollView {
                    VStack(alignment: .leading, spacing: 14) {
                        header
                        heatmapPanel(width: content - 28)
                        rangeChips
                        kpiRow(jump: { jump(to: $0, proxy: proxy) })
                        barPanel(width: content - 28)
                        twoColumns(width: content)
                        threeColumns(width: content)
                    }
                    .padding(PageMetrics.inset)
                    .frame(maxWidth: .infinity, alignment: .leading)
                }
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(Palette.bg)
    }

    // MARK: - 头部

    /// 顶部日期摘要（大标题「概览」已按用户要求去掉：只有设置保留大标题）。
    private var header: some View {
        Text("今天 · \(DayBarFormat.monthDay.string(from: Date())) · 今日已完成 \(todayDone) 项")
            .font(Palette.font(11))
            .foregroundStyle(Palette.text3)
    }

    // MARK: - 时段选择

    /// 三档时段：近 7 天 / 近 30 天 / 全部。
    private var rangeChips: some View {
        HStack(spacing: 3) {
            ForEach(OverviewRange.all) { r in
                let active = rangeDays == r.days
                Button {
                    Task { await client.reloadOverviewRange(days: r.days) }
                } label: {
                    Text(r.label)
                        .font(Palette.font(11.5, weight: active ? .semibold : .regular))
                        .foregroundStyle(active ? Palette.text : Palette.text2)
                        .padding(.horizontal, 10)
                        .padding(.vertical, 4)
                        .background(
                            RoundedRectangle(cornerRadius: 6, style: .continuous)
                                .fill(active ? Palette.scheme.opacity(0.14) : Color.clear)
                        )
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .focusEffectDisabled()
                .help(r.days == 0 ? "统计全部时间" : "只统计最近 \(r.days) 天")
            }
        }
        .padding(2)
        .background(
            RoundedRectangle(cornerRadius: 8, style: .continuous)
                .fill(Palette.grayLight)
        )
    }

    // MARK: - KPI 卡片

    /// KPI 数字直接取三个面板的条数（待办含逾期），点一下定位到对应面板。
    private func kpiRow(jump: @escaping (PanelKind) -> Void) -> some View {
        HStack(spacing: 10) {
            KPICard(value: overview.done.count, label: "已完成", tint: Palette.green,
                    icon: "checkmark.circle") { jump(.done) }
            KPICard(value: overview.overdue.count, label: "逾期", tint: Palette.red,
                    icon: "exclamationmark.triangle") { jump(.overdue) }
            KPICard(value: overview.pending.count, label: "待办", tint: Palette.scheme,
                    icon: "list.bullet") { jump(.pending) }
        }
    }

    private func jump(to kind: PanelKind, proxy: ScrollViewProxy) {
        withAnimation(.easeInOut(duration: 0.25)) {
            proxy.scrollTo(kind, anchor: .top)
        }
        flashPanel(kind)
    }

    /// 定位后给面板描边高亮约 1.2 秒（与 Windows 端一致）。
    private func flashPanel(_ kind: PanelKind) {
        flash = kind
        flashToken += 1
        let token = flashToken
        Task {
            try? await Task.sleep(nanoseconds: 1_200_000_000)
            if flashToken == token { flash = nil }
        }
    }

    // MARK: - 任务热力图（全年）

    /// 热力图当前显示的年份（0 = 今天所在年，客户端持有，切页面不丢）。
    private var heatYear: Int { client.overviewYear }

    /// 热力图实际显示的年份（0 表示今年，要换成具体数字）。
    private var shownHeatYear: Int {
        heatYear == 0 ? Calendar.current.component(.year, from: Date()) : heatYear
    }

    /// 可切换的年份范围：今年往前 5 年、往后 1 年；
    /// 若任务里还有更早 / 更晚的年份，把范围撑开（与 Windows 端同一套规则）。
    private var heatYearRange: ClosedRange<Int> {
        let cal = Calendar.current
        let thisYear = cal.component(.year, from: Date())
        var minYear = thisYear - 5
        var maxYear = thisYear + 1
        for t in client.tasks {
            let year = t.start.map { cal.component(.year, from: $0) }
                ?? t.createdAt.map { cal.component(.year, from: Date(timeIntervalSince1970: Double($0) / 1000)) }
                ?? thisYear
            minYear = min(minYear, year)
            maxYear = max(maxYear, year)
        }
        return minYear...maxYear
    }

    private func shiftHeatYear(_ delta: Int) {
        let range = heatYearRange
        let next = min(range.upperBound, max(range.lowerBound, shownHeatYear + delta))
        Task { await client.reloadOverviewYear(next) }
    }

    /// 年份切换器：左右箭头 + 年份（点年份回到今年）。
    private func yearPicker(year: Int) -> some View {
        HStack(spacing: 2) {
            Button { shiftHeatYear(-1) } label: {
                Image(systemName: "chevron.left")
                    .font(Palette.font(10, weight: .semibold))
                    .frame(width: 20, height: 20)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .focusEffectDisabled()
            .foregroundStyle(Palette.text2)
            .help("上一年")

            Button { Task { await client.reloadOverviewYear(0) } } label: {
                // ⚠️ 必须用 verbatim：`Text("\(year) 年")` 走的是 LocalizedStringKey，
                // 整数会被按当前 locale 格式化，2027 会变成「2,027 年」。
                Text(verbatim: "\(year) 年")
                    .font(Palette.font(12, weight: .medium))
                    .foregroundStyle(Palette.text2)
            }
            .buttonStyle(.plain)
            .focusEffectDisabled()
            .help("回到今年")

            Button { shiftHeatYear(1) } label: {
                Image(systemName: "chevron.right")
                    .font(Palette.font(10, weight: .semibold))
                    .frame(width: 20, height: 20)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .focusEffectDisabled()
            .foregroundStyle(Palette.text2)
            .help("下一年")
        }
    }

    private func heatmapPanel(width: CGFloat) -> some View {
        let year = shownHeatYear
        return OverviewPanel("任务热力图", right: { yearPicker(year: year) }) {
            YearHeatmap(year: year,
                        heat: heatMap,
                        width: max(0, width),
                        onPick: onPickDate)
        }
    }

    /// dayKey（本地自然日零点）→ 当天任务数。
    private var heatMap: [Int64: Int] {
        var map: [Int64: Int] = [:]
        for item in overview.yearHeat {
            map[item.dayKey] = item.count
        }
        return map
    }

    // MARK: - 完成柱状图

    private func barPanel(width: CGFloat) -> some View {
        OverviewPanel("近 \(barDays) 天完成", subtitle: "合计 \(weekTotal) 项") {
            WeeklyBarChart(days: weekDays, width: max(0, width))
        }
    }

    /// 柱状图逐日的完成数（agent 按当前时段算好）。
    private var weekDays: [DayCount] {
        stats.week.map { DayCount(day: DayBarFormat.date(ms: $0.dayKey), count: $0.count) }
    }

    /// 柱状图覆盖多少天：近 7 天 → 7，近 30 天 → 30，全部 → 最近 30 天。
    private var barDays: Int { max(1, weekDays.count) }
    private var weekTotal: Int { weekDays.reduce(0) { $0 + $1.count } }
    private var todayDone: Int { weekDays.last?.count ?? 0 }

    // MARK: - 分类与项目

    private var doneCount: Int { stats.doneCount }

    private var categorySlices: [CategorySlice] {
        stats.categories.map { CategorySlice(name: $0.name, count: $0.count) }
    }

    private var projectSlices: [ProjectSlice] {
        stats.projects.map { ProjectSlice(name: $0.name, count: $0.count) }
    }

    /// 时间分布 + 项目统计：宽屏并排，窄屏竖排（断点与 Windows 端一致）。
    @ViewBuilder
    private func twoColumns(width: CGFloat) -> some View {
        if width >= 820 {
            HStack(alignment: .top, spacing: 14) {
                categoryPanel
                projectPanel
            }
        } else {
            VStack(alignment: .leading, spacing: 14) {
                categoryPanel
                projectPanel
            }
        }
    }

    private var categoryPanel: some View {
        OverviewPanel("分类统计", subtitle: doneCount > 0 ? "共 \(doneCount) 项已完成" : nil) {
            CategoryBreakdown(slices: categorySlices)
        }
    }

    private var projectPanel: some View {
        OverviewPanel("项目统计", subtitle: doneCount > 0 ? "共 \(doneCount) 项已完成" : nil) {
            ProjectBreakdown(projects: projectSlices)
        }
    }

    // MARK: - 三面板任务明细

    /// 三个任务面板：宽屏三列，窄屏竖排（断点与 Windows 端一致）。
    @ViewBuilder
    private func threeColumns(width: CGFloat) -> some View {
        if width >= 900 {
            HStack(alignment: .top, spacing: 14) {
                donePanel
                overduePanel
                pendingPanel
            }
        } else {
            VStack(alignment: .leading, spacing: 14) {
                donePanel
                overduePanel
                pendingPanel
            }
        }
    }

    private var donePanel: some View {
        taskPanel(.done, title: "已完成任务", stampHeader: "完成时间", tasks: overview.done)
    }

    private var overduePanel: some View {
        taskPanel(.overdue, title: "逾期任务", stampHeader: "截止时间", tasks: overview.overdue)
    }

    private var pendingPanel: some View {
        taskPanel(.pending, title: "待办任务", stampHeader: "时间", tasks: overview.pending)
    }

    private func taskPanel(_ kind: PanelKind, title: String,
                           stampHeader: String, tasks: [TaskDTO]) -> some View {
        OverviewPanel(title, subtitle: "共 \(tasks.count) 项") {
            if tasks.isEmpty {
                Text(emptyHint(kind))
                    .font(Palette.font(11))
                    .foregroundStyle(Palette.text3)
                    .padding(.vertical, 8)
            } else {
                VStack(spacing: 0) {
                    HStack(spacing: 8) {
                        Text("任务")
                        Spacer(minLength: 8)
                        Text(stampHeader)
                            .frame(width: 92, alignment: .trailing)
                    }
                    .font(Palette.font(10))
                    .foregroundStyle(Palette.text3)
                    .padding(.bottom, 6)

                    ScrollView {
                        LazyVStack(spacing: 0) {
                            ForEach(tasks) { task in
                                taskRow(task, kind: kind)
                                Rectangle()
                                    .fill(Palette.line)
                                    .frame(height: 1)
                            }
                        }
                    }
                    .frame(maxHeight: 236)
                }
            }
        }
        .overlay(
            RoundedRectangle(cornerRadius: 12, style: .continuous)
                .strokeBorder(Palette.scheme, lineWidth: 1.5)
                .opacity(flash == kind ? 1 : 0)
        )
        .id(kind)
    }

    private func emptyHint(_ kind: PanelKind) -> String {
        switch kind {
        case .done: return "该时段没有已完成任务"
        case .overdue: return "该时段没有逾期任务"
        case .pending: return "该时段没有待办任务"
        }
    }

    private func taskRow(_ task: TaskDTO, kind: PanelKind) -> some View {
        HStack(spacing: 8) {
            CategoryDot(category: task.category, size: 7)
            Text(task.title)
                .font(Palette.font(12))
                .foregroundStyle(Palette.text)
                .lineLimit(1)
            Spacer(minLength: 8)
            Text(stampText(task, kind))
                .font(Palette.font(11))
                .foregroundStyle(Palette.text3)
                .frame(width: 92, alignment: .trailing)
        }
        .padding(.vertical, 6)
        .contentShape(Rectangle())
        .onTapGesture { onEditTask(task) }
        .help(TaskTip.text(task))
    }

    /// 时间列：已完成看完成时刻，逾期看截止时刻，待办看（有结束看结束，否则看起始）。
    private func stampText(_ task: TaskDTO, _ kind: PanelKind) -> String {
        let ms: Int64?
        switch kind {
        case .done: ms = task.doneAt
        case .overdue: ms = task.dueAt
        case .pending: ms = task.hasDeadline ? task.dueAt : task.startAt
        }
        guard let ms, let date = Epoch.date(ms) else { return "—" }
        return DayBarFormat.monthDayClock.string(from: date)
    }
}

// MARK: - 时段

/// 概览页的统计时段。days = 0 表示全部时间。
private struct OverviewRange: Identifiable {
    let days: Int
    let label: String

    var id: Int { days }

    static let all: [OverviewRange] = [
        OverviewRange(days: 7, label: "近 7 天"),
        OverviewRange(days: 30, label: "近 30 天"),
        OverviewRange(days: 0, label: "全部"),
    ]
}

// MARK: - KPI 卡片

private struct KPICard: View {
    let value: Int
    let label: String
    let tint: Color
    let icon: String
    var onClick: (() -> Void)?

    var body: some View {
        Button {
            onClick?()
        } label: {
            HStack(spacing: 10) {
                Image(systemName: icon)
                    .font(Palette.font(14, weight: .medium))
                    .foregroundStyle(tint)
                    .frame(width: 30, height: 30)
                    .background(Circle().fill(tint.opacity(0.18)))

                VStack(alignment: .leading, spacing: 1) {
                    Text("\(value)")
                        .font(Palette.font(22, weight: .semibold, design: .rounded))
                        .foregroundStyle(tint)
                    Text(label)
                        .font(Palette.font(11))
                        .foregroundStyle(Palette.text3)
                }
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 9)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(
                RoundedRectangle(cornerRadius: 10, style: .continuous)
                    .fill(tint.opacity(0.10))
            )
            .overlay(
                RoundedRectangle(cornerRadius: 10, style: .continuous)
                    .strokeBorder(tint.opacity(0.20), lineWidth: 1)
            )
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .focusEffectDisabled()
        .help(onClick == nil ? "" : "定位到「\(label)」面板")
    }
}

// MARK: - 通用面板

private struct OverviewPanel<Content: View>: View {
    private let title: String
    private let subtitle: String?
    private let right: AnyView?
    private let content: Content

    init(_ title: String, subtitle: String? = nil, @ViewBuilder content: () -> Content) {
        self.title = title
        self.subtitle = subtitle
        self.right = nil
        self.content = content()
    }

    /// 带右侧控件的面板（年份切换器放在标题行右端）。
    init<Right: View>(_ title: String, subtitle: String? = nil,
                       @ViewBuilder right: () -> Right,
                       @ViewBuilder content: () -> Content) {
        self.title = title
        self.subtitle = subtitle
        self.right = AnyView(right())
        self.content = content()
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 6) {
                Text(title)
                    .font(Palette.font(12, weight: .semibold))
                    .foregroundStyle(Palette.title)
                if let subtitle {
                    Text(subtitle)
                        .font(Palette.font(10))
                        .foregroundStyle(Palette.text3)
                }
                Spacer(minLength: 0)
                if let right {
                    right
                }
            }
            content
        }
        .padding(14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(
            RoundedRectangle(cornerRadius: 12, style: .continuous)
                .fill(Palette.card)
        )
        .overlay(
            RoundedRectangle(cornerRadius: 12, style: .continuous)
                .strokeBorder(Palette.line, lineWidth: 1)
        )
    }
}

// MARK: - 完成柱状图

private struct DayCount: Identifiable {
    let day: Date
    let count: Int
    var id: Date { day }
}

/// 近 N 天完成柱状图。
///
/// 7 天用星期标注，30 天用 M/d 并按可用宽度抽稀（今天必标）；
/// 所有非零柱统一用配色方案色，今天不再特殊着色（与 Windows 端一致）。
private struct WeeklyBarChart: View {
    let days: [DayCount]
    /// 可用宽度（用来算列宽、柱宽与标签抽稀间隔）。
    let width: CGFloat

    private var peak: Int { max(1, days.map(\.count).max() ?? 0) }
    /// 列多的时候（近 30 天）柱子收窄、数字与日期只留关键的，避免互相压住。
    private var dense: Bool { days.count > 14 }
    private var colW: CGFloat { width / CGFloat(max(1, days.count)) }
    private var barW: CGFloat { dense ? max(2, min(20, colW - 4)) : 20 }

    /// 日期标注的抽稀间隔：标签之间至少留 6pt。
    private var step: Int {
        guard dense else { return 1 }
        let dateW: CGFloat = 30          // "12/31" 的大致宽度
        return max(1, Int(ceil((dateW + 6) / max(1, colW))))
    }

    var body: some View {
        HStack(alignment: .bottom, spacing: 0) {
            ForEach(Array(days.enumerated()), id: \.element.id) { index, item in
                column(for: item, index: index)
                    .frame(maxWidth: .infinity)
            }
        }
        .frame(width: width, height: 104, alignment: .bottom)
    }

    private func column(for item: DayCount, index: Int) -> some View {
        let ratio = CGFloat(item.count) / CGFloat(peak)
        let barHeight: CGFloat = item.count == 0 ? 2 : max(6, 78 * ratio)
        // 密集时只给有数据的日子标数字；日期从今天往前每 step 天标一个，今天必标。
        let showCount = !dense || item.count > 0
        let isLast = index == days.count - 1
        let showDate = !dense || isLast || (days.count - 1 - index) % step == 0

        return VStack(spacing: 4) {
            Text(showCount ? "\(item.count)" : "")
                .font(Palette.font(10))
                .foregroundStyle(Palette.text3)
            RoundedRectangle(cornerRadius: 3, style: .continuous)
                .fill(item.count == 0 ? Palette.line : Palette.scheme)
                .frame(width: barW, height: barHeight)
            Text(showDate ? dateLabel(item.day) : "")
                .font(Palette.font(10))
                .foregroundStyle(Palette.text3)
        }
        .frame(maxWidth: .infinity)
    }

    private func dateLabel(_ day: Date) -> String {
        dense ? DayBarFormat.shortSlash.string(from: day) : DayBarFormat.weekdayName(day)
    }
}

// MARK: - 任务热力图

/// 任务热力图（GitHub 贡献图样式）。
///
/// 周日为每周首日，约 53 列 × 7 行；顶部中文月份，左侧一/三/五；
/// 格子边长随宽度在 6–14pt 之间自适应。
/// 0 = 灰；1 / 2 / 3 / ≥4 分别用配色方案色的 30% / 55% / 80% / 100%。
/// 悬停显示「M月d日 · N 项任务」；点击回调节点（由页面跳到日历并选中该日）。
private struct YearHeatmap: View {
    let year: Int
    /// dayKey（本地自然日零点）→ 当天任务数。
    let heat: [Int64: Int]
    /// 热力图自身的可用宽度。
    let width: CGFloat
    let onPick: (Date) -> Void

    @State private var hoverDay: Date?
    @State private var hoverPoint: CGPoint = .zero

    private let cal = Calendar.current
    private let cellMin: CGFloat = 6
    private let cellMax: CGFloat = 14
    private let cellGap: CGFloat = 2
    private let leftGutter: CGFloat = 18
    private let topHeight: CGFloat = 16

    private var yearStart: Date {
        cal.date(from: DateComponents(year: year, month: 1, day: 1)) ?? Date()
    }

    /// 周日 = 0 的偏移（1 月 1 日落在这一周的第几格）。
    private var offset: Int {
        let weekday = cal.component(.weekday, from: yearStart)   // 1 = 周日 … 7 = 周六
        return weekday - 1
    }

    private var dayCount: Int {
        cal.range(of: .day, in: .year, for: yearStart)?.count ?? 365
    }

    private var weeks: Int { (offset + dayCount + 6) / 7 }

    private var cell: CGFloat {
        guard width > 0 else { return cellMin }
        let avail = width - leftGutter - cellGap * CGFloat(weeks - 1)
        return min(max(avail / CGFloat(weeks), cellMin), cellMax)
    }

    /// 网格起点：整块在当前宽度下居中。
    private var gridLeft: CGFloat {
        let total = leftGutter + CGFloat(weeks) * cell + CGFloat(weeks - 1) * cellGap
        return max(leftGutter, (width - total) / 2 + leftGutter)
    }

    private var gridTop: CGFloat { topHeight }
    private var height: CGFloat { gridTop + 7 * cell + 6 * cellGap }

    var body: some View {
        Canvas { ctx, size in
            draw(in: ctx, size: size)
        }
        .frame(width: width, height: height)
        .onContinuousHover { phase in
            switch phase {
            case .active(let point):
                hoverPoint = point
                hoverDay = hitTest(point)
            case .ended:
                hoverDay = nil
            }
        }
        .onTapGesture(count: 1, coordinateSpace: .local) { point in
            if let day = hitTest(point) { onPick(day) }
        }
    }

    // MARK: 绘制

    private func draw(in ctx: GraphicsContext, size: CGSize) {
        // 格子
        for d in 0..<dayCount {
            guard let date = cal.date(byAdding: .day, value: d, to: yearStart) else { continue }
            let idx = offset + d
            let col = idx / 7
            let row = idx % 7
            let x = gridLeft + CGFloat(col) * (cell + cellGap)
            let y = gridTop + CGFloat(row) * (cell + cellGap)
            let count = heat[DayBarFormat.dayKeyMs(date)] ?? 0
            let rect = CGRect(x: x, y: y, width: cell, height: cell)
            ctx.fill(Path(roundedRect: rect, cornerRadius: 2), with: .color(color(for: count)))
        }

        // 月份标签：放在每月第一天所在列，和上一个标签重叠时跳过。
        var lastRight = CGFloat.leastNormalMagnitude
        for m in 1...12 {
            guard let first = cal.date(from: DateComponents(year: year, month: m, day: 1)) else { continue }
            let days = cal.dateComponents([.day], from: yearStart, to: first).day ?? 0
            let col = (offset + days) / 7
            let x = gridLeft + CGFloat(col) * (cell + cellGap)
            let label = ctx.resolve(Text("\(m)月")
                .font(Palette.font(9))
                .foregroundStyle(Palette.text3))
            let textWidth = label.measure(in: size).width
            if x < lastRight + 4 { continue }
            if x + textWidth > size.width { continue }
            ctx.draw(label, at: CGPoint(x: x, y: 5), anchor: .leading)
            lastRight = x + textWidth
        }

        // 左侧星期标签：一 / 三 / 五（行号 1 / 3 / 5，周日为首行）。
        // `.leading` 锚点的 y 是文本的垂直中心，所以直接取对应行的格子中心
        //（之前多减了半个字高，标签整体偏上）。
        for (row, text) in [(1, "一"), (3, "三"), (5, "五")] {
            let label = ctx.resolve(Text(text)
                .font(Palette.font(8.5))
                .foregroundStyle(Palette.text3))
            let y = gridTop + CGFloat(row) * (cell + cellGap) + cell / 2
            ctx.draw(label, at: CGPoint(x: gridLeft - leftGutter, y: y), anchor: .leading)
        }

        drawTip(in: ctx, size: size)
    }

    /// 悬停气泡：日期 + 当天任务数。
    private func drawTip(in ctx: GraphicsContext, size: CGSize) {
        guard let day = hoverDay else { return }
        let count = heat[DayBarFormat.dayKeyMs(day)] ?? 0
        let label = ctx.resolve(Text("\(DayBarFormat.monthDay.string(from: day)) · \(count) 项任务")
            .font(Palette.font(10.5))
            .foregroundStyle(Palette.text))
        let textSize = label.measure(in: size)
        let padX: CGFloat = 10
        let padY: CGFloat = 7
        let boxW = textSize.width + padX * 2
        let boxH = textSize.height + padY * 2

        var x = hoverPoint.x + 14
        if x + boxW > size.width - 4 { x = hoverPoint.x - boxW - 14 }
        var y = hoverPoint.y + 18
        if y + boxH > size.height - 4 { y = hoverPoint.y - boxH - 12 }
        x = min(max(x, 4), max(4, size.width - boxW - 4))
        y = min(max(y, 4), max(4, size.height - boxH - 4))

        let box = CGRect(x: x, y: y, width: boxW, height: boxH)
        ctx.fill(Path(roundedRect: box, cornerRadius: 8), with: .color(Palette.card))
        ctx.stroke(Path(roundedRect: box, cornerRadius: 8), with: .color(Palette.line), lineWidth: 1)
        ctx.draw(label, at: CGPoint(x: box.minX + padX, y: box.minY + padY), anchor: .topLeading)
    }

    /// 任务数 → 颜色深浅（与 Windows 端 YearHeatmap 一致）。
    private func color(for count: Int) -> Color {
        switch count {
        case ...0: return Palette.line
        case 1: return Palette.scheme.opacity(0.30)
        case 2: return Palette.scheme.opacity(0.55)
        case 3: return Palette.scheme.opacity(0.80)
        default: return Palette.scheme
        }
    }

    /// 命中测试：指针落在哪一格上。
    private func hitTest(_ point: CGPoint) -> Date? {
        guard width > 0 else { return nil }
        if point.x < gridLeft || point.y < gridTop { return nil }
        let col = Int((point.x - gridLeft) / (cell + cellGap))
        let row = Int((point.y - gridTop) / (cell + cellGap))
        guard col >= 0, col < weeks, row >= 0, row < 7 else { return nil }
        let cellX = gridLeft + CGFloat(col) * (cell + cellGap)
        let cellY = gridTop + CGFloat(row) * (cell + cellGap)
        if point.x > cellX + cell || point.y > cellY + cell { return nil }
        let d = col * 7 + row - offset
        guard d >= 0, d < dayCount else { return nil }
        return cal.date(byAdding: .day, value: d, to: yearStart)
    }
}

// MARK: - 分类占比环形图

private struct CategorySlice: Identifiable {
    let name: String
    let count: Int
    var id: String { name }
}

/// 一段弧的起止位置（0...1 的比例，0 从正上方开始）。
private struct SliceArc: Identifiable {
    let prefix: String
    let start: Double
    let end: Double
    var id: String { prefix }
}

/// 用 Path.addArc 画出的环形弧段，描边而非填充，所以半径内缩半个线宽。
private struct DonutArcShape: Shape {
    var start: Double
    var end: Double
    var lineWidth: CGFloat = 14

    func path(in rect: CGRect) -> Path {
        var path = Path()
        let center = CGPoint(x: rect.midX, y: rect.midY)
        let radius = min(rect.width, rect.height) / 2 - lineWidth / 2
        let span = max(0, min(1, end - start))
        guard radius > 0, span > 0 else { return path }

        if span >= 0.9999 {
            path.addEllipse(in: CGRect(x: center.x - radius,
                                       y: center.y - radius,
                                       width: radius * 2,
                                       height: radius * 2))
            return path
        }

        let from = Angle.degrees(360 * start - 90)
        let to = Angle.degrees(360 * (start + span) - 90)
        path.addArc(center: center, radius: radius, startAngle: from, endAngle: to, clockwise: false)
        return path
    }
}

private struct CategoryBreakdown: View {
    let slices: [CategorySlice]

    private var total: Int { slices.reduce(0) { $0 + $1.count } }

    private var arcs: [SliceArc] {
        guard total > 0 else { return [] }
        var acc = 0.0
        var result: [SliceArc] = []
        for slice in slices {
            let fraction = Double(slice.count) / Double(total)
            result.append(SliceArc(prefix: slice.name, start: acc, end: acc + fraction))
            acc += fraction
        }
        return result
    }

    var body: some View {
        if slices.isEmpty {
            Text("还没有已完成的任务")
                .font(Palette.font(11))
                .foregroundStyle(Palette.text3)
                .padding(.vertical, 8)
        } else {
            HStack(alignment: .center, spacing: 22) {
                donut
                legend
                Spacer(minLength: 0)
            }
        }
    }

    private var donut: some View {
        ZStack {
            Circle()
                .strokeBorder(Palette.grayLight, lineWidth: 14)
            ForEach(arcs) { arc in
                DonutArcShape(start: arc.start, end: arc.end)
                    .stroke(
                        Palette.category(arc.prefix),
                        style: StrokeStyle(lineWidth: 14, lineCap: .butt)
                    )
            }
            VStack(spacing: 0) {
                Text("\(total)")
                    .font(Palette.font(18, weight: .semibold, design: .rounded))
                    .foregroundStyle(Palette.text)
                Text("已完成")
                    .font(Palette.font(10))
                    .foregroundStyle(Palette.text3)
            }
        }
        .frame(width: 110, height: 110)
        .padding(8)
    }

    private var legend: some View {
        VStack(alignment: .leading, spacing: 6) {
            ForEach(slices) { slice in
                HStack(spacing: 6) {
                    Circle()
                        .fill(Palette.category(slice.name))
                        .frame(width: 8, height: 8)
                    Text(slice.name)
                        .font(Palette.font(11))
                        .foregroundStyle(Palette.text2)
                    Spacer(minLength: 12)
                    Text("\(slice.count)")
                        .font(Palette.font(11, weight: .medium))
                        .foregroundStyle(Palette.text)
                    Text(percentText(slice))
                        .font(Palette.font(10))
                        .foregroundStyle(Palette.text3)
                        .frame(width: 38, alignment: .trailing)
                }
                .frame(maxWidth: 220)
            }
        }
    }

    private func percentText(_ slice: CategorySlice) -> String {
        guard total > 0 else { return "0%" }
        let pct = Double(slice.count) / Double(total) * 100
        return "\(Int(pct.rounded()))%"
    }
}

// MARK: - 项目统计

private struct ProjectSlice: Identifiable {
    let name: String
    let count: Int
    var id: String { name }
}

/// 按项目统计已完成量：名称 + 占比条 + 数量 + 百分比。
/// 占比条以「最多的那个项目」为满格参照。
private struct ProjectBreakdown: View {
    let projects: [ProjectSlice]

    private var total: Int { projects.reduce(0) { $0 + $1.count } }
    private var peak: Int { max(1, projects.map(\.count).max() ?? 0) }

    var body: some View {
        if projects.isEmpty {
            Text("还没有已完成的任务")
                .font(Palette.font(11))
                .foregroundStyle(Palette.text3)
                .padding(.vertical, 8)
        } else {
            VStack(alignment: .leading, spacing: 8) {
                ForEach(projects) { p in
                    HStack(spacing: 10) {
                        Text(p.name)
                            .font(Palette.font(11))
                            .foregroundStyle(Palette.text2)
                            .frame(width: 96, alignment: .leading)
                            .lineLimit(1)

                        GeometryReader { geo in
                            ZStack(alignment: .leading) {
                                Capsule()
                                    .fill(Palette.grayLight)
                                Capsule()
                                    .fill(Palette.scheme)
                                    .frame(width: max(2, geo.size.width * CGFloat(p.count) / CGFloat(peak)))
                            }
                        }
                        .frame(height: 6)

                        Text("\(p.count)")
                            .font(Palette.font(11, weight: .medium))
                            .foregroundStyle(Palette.text)
                            .frame(width: 34, alignment: .trailing)

                        Text(percentText(p))
                            .font(Palette.font(10))
                            .foregroundStyle(Palette.text3)
                            .frame(width: 38, alignment: .trailing)
                    }
                }
            }
        }
    }

    private func percentText(_ p: ProjectSlice) -> String {
        guard total > 0 else { return "0%" }
        let pct = Double(p.count) / Double(total) * 100
        return "\(Int(pct.rounded()))%"
    }
}
