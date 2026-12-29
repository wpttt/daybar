import SwiftUI

// 「概览」（原「回顾与总结」，对齐 Windows 端 OverviewPage）。
//
// 所有统计都由 agent 算好（tasks.stats，规则在 Core 的 TaskStats 里）：
//   · KPI：完成数 / 逾期数 / 待办数
//   · 完成柱状图（矩形自绘，Y 轴按峰值等比缩放）
//   · 时间分布环形图（Path.addArc 画弧段 + 图例）
//   · 项目统计（按项目列已完成数与占比）
//   · 最近完成的任务明细
//
// 以前这些全是**写在 body 里现算**的：光柱状图就是 7 遍全量遍历，
// 分类占比、待办数、逾期数各再来一遍——每重绘一次就全表扫一次。
//
// 顶部可以切统计时段（近 7 天 / 近 30 天 / 全部）：
// 时段内的完成数、分类占比、项目统计、任务明细都跟着变；
// 逾期与待办是**当前状态**，不随时段变（与 Windows 端一致）。

struct ReviewView: View {
    @ObservedObject var client: DayBarClient

    /// 统计时段（天）：0 = 全部时间。存在 client 里，切页回来还保留。
    private var rangeDays: Int { client.reviewRangeDays }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                header
                rangeChips
                kpiRow
                ReviewPanel("近 \(barDays) 天完成", subtitle: "合计 \(weekTotal) 项") {
                    WeeklyBarChart(days: weekDays)
                }
                ReviewPanel("时间分布", subtitle: doneCount > 0 ? "共 \(doneCount) 项已完成" : nil) {
                    CategoryBreakdown(slices: categorySlices)
                }
                ReviewPanel("项目统计", subtitle: doneCount > 0 ? "共 \(doneCount) 项已完成" : nil) {
                    ProjectBreakdown(projects: projectSlices)
                }
                ReviewPanel("任务明细", subtitle: "最近完成") {
                    detailTable
                }
            }
            .padding(16)
            .frame(maxWidth: .infinity, alignment: .leading)
        }
        .background(Palette.bg)
    }

    // MARK: 头部

    private var header: some View {
        VStack(alignment: .leading, spacing: 2) {
            Text("概览")
                .font(Palette.font(16, weight: .semibold))
                .foregroundStyle(Palette.text)
            Text("今天 · \(ReviewTime.monthDay.string(from: Date())) · 今日已完成 \(todayDone) 项")
                .font(Palette.font(11))
                .foregroundStyle(Palette.text3)
        }
    }

    // MARK: 时段选择

    /// 三档时段：近 7 天 / 近 30 天 / 全部。
    private var rangeChips: some View {
        HStack(spacing: 3) {
            ForEach(ReviewRange.all) { r in
                let active = rangeDays == r.days
                Button {
                    Task { await client.reloadReviewStats(days: r.days) }
                } label: {
                    Text(r.label)
                        .font(Palette.font(11.5, weight: active ? .semibold : .regular))
                        .foregroundStyle(active ? Palette.text : Palette.text2)
                        .padding(.horizontal, 10)
                        .padding(.vertical, 4)
                        .background(
                            RoundedRectangle(cornerRadius: 6, style: .continuous)
                                .fill(active ? Palette.accent.opacity(0.14) : Color.clear)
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

    // MARK: KPI 卡片

    private var kpiRow: some View {
        HStack(spacing: 10) {
            KPICard(value: doneCount, label: "已完成", tint: Palette.green, icon: "checkmark.circle")
            KPICard(value: overdueCount, label: "逾期", tint: Palette.red, icon: "exclamationmark.triangle")
            KPICard(value: pendingCount, label: "待办", tint: Palette.text2, icon: "list.bullet")
        }
    }

    // MARK: 统计
    //
    // 下面每一个都是从 client.reviewStats 里直接读现成的值——body 里不再有任何
    // O(任务数) 的计算。

    private var doneCount: Int { client.reviewStats.doneCount }
    private var overdueCount: Int { client.reviewStats.overdueCount }
    private var pendingCount: Int { client.reviewStats.pendingCount }

    /// 柱状图逐日的完成数（agent 按当前时段算好）。
    ///
    /// 按天分桶是 agent 做的（Core 的 TaskStats），这里只把「自然日零点」
    /// 还原成 Date 拿来显示星期几。
    private var weekDays: [DayCount] {
        client.reviewStats.week.map {
            DayCount(day: DayBarFormat.date(ms: $0.dayKey), count: $0.count)
        }
    }

    /// 柱状图覆盖多少天：近 7 天 → 7，近 30 天 → 30，全部 → 最近 30 天。
    private var barDays: Int { max(1, weekDays.count) }

    private var weekTotal: Int { weekDays.reduce(0) { $0 + $1.count } }
    private var todayDone: Int { weekDays.last?.count ?? 0 }

    /// 按分类统计已完成任务；固定顺序 工作/学习/生活/个人，其余按名字排在后面。
    private var categorySlices: [CategorySlice] {
        client.reviewStats.categories.map { CategorySlice(name: $0.name, count: $0.count) }
    }

    /// 按项目统计已完成任务（没填项目的归到「未填项目」）。
    private var projectSlices: [ProjectSlice] {
        client.reviewStats.projects.map { ProjectSlice(name: $0.name, count: $0.count) }
    }

    /// 最近完成的 8 条（agent 已经排好序）。
    private var recentDone: [TaskDTO] { client.reviewStats.recentDone }

    // MARK: 明细表

    @ViewBuilder
    private var detailTable: some View {
        if recentDone.isEmpty {
            Text("还没有已完成的任务")
                .font(Palette.font(11))
                .foregroundStyle(Palette.text3)
                .padding(.vertical, 8)
        } else {
            VStack(spacing: 0) {
                HStack(spacing: 8) {
                    Text("任务")
                    Spacer(minLength: 8)
                    Text("完成时间")
                        .frame(width: 92, alignment: .trailing)
                }
                .font(Palette.font(10))
                .foregroundStyle(Palette.text3)
                .padding(.bottom, 6)

                ForEach(recentDone) { task in
                    HStack(spacing: 8) {
                        CategoryDot(category: task.category, size: 7)
                        Text(task.title)
                            .font(Palette.font(12))
                            .foregroundStyle(Palette.text)
                            .lineLimit(1)
                        Spacer(minLength: 8)
                        Text(ReviewTime.stampText(task.doneAt))
                            .font(Palette.font(11))
                            .foregroundStyle(Palette.text3)
                            .frame(width: 92, alignment: .trailing)
                    }
                    .padding(.vertical, 6)
                    Rectangle()
                        .fill(Palette.line)
                        .frame(height: 1)
                }
            }
        }
    }
}

// MARK: - 时段

/// 回顾页的统计时段。days = 0 表示全部时间。
private struct ReviewRange: Identifiable {
    let days: Int
    let label: String

    var id: Int { days }

    static let all: [ReviewRange] = [
        ReviewRange(days: 7, label: "近 7 天"),
        ReviewRange(days: 30, label: "近 30 天"),
        ReviewRange(days: 0, label: "全部"),
    ]
}

// MARK: - KPI 卡片

private struct KPICard: View {
    let value: Int
    let label: String
    let tint: Color
    let icon: String

    var body: some View {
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
    }
}

// MARK: - 通用面板

private struct ReviewPanel<Content: View>: View {
    private let title: String
    private let subtitle: String?
    private let content: Content

    init(_ title: String, subtitle: String? = nil, @ViewBuilder content: () -> Content) {
        self.title = title
        self.subtitle = subtitle
        self.content = content()
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 6) {
                Text(title)
                    .font(Palette.font(12, weight: .semibold))
                    .foregroundStyle(Palette.text)
                if let subtitle {
                    Text(subtitle)
                        .font(Palette.font(10))
                        .foregroundStyle(Palette.text3)
                }
                Spacer(minLength: 0)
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

/// 纯矩形自绘：每根柱子高度 = 当天数量 / 峰值 × 基准高度，柱顶标数字。
private struct WeeklyBarChart: View {
    let days: [DayCount]

    private var peak: Int { max(1, days.map(\.count).max() ?? 0) }

    /// 列多的时候（近 30 天）柱子收窄、数字与日期只留关键的，避免互相压住。
    private var dense: Bool { days.count > 14 }

    var body: some View {
        HStack(alignment: .bottom, spacing: dense ? 2 : 12) {
            ForEach(Array(days.enumerated()), id: \.element.id) { index, item in
                column(for: item, isFirst: index == 0)
            }
        }
        .frame(maxWidth: .infinity)
    }

    private func column(for item: DayCount, isFirst: Bool) -> some View {
        let isToday = Calendar.current.isDateInToday(item.day)
        let ratio = CGFloat(item.count) / CGFloat(peak)
        let barHeight: CGFloat = item.count == 0 ? 2 : max(6, 78 * ratio)
        let barColor: Color = item.count == 0
            ? Palette.line
            : (isToday ? Palette.accent : Palette.accent.opacity(0.35))
        let barWidth: CGFloat = dense ? 6 : 20

        return VStack(spacing: 4) {
            // 密集时只给有数据的日子标数字（其余留空占位，列高不变）。
            Text((!dense || item.count > 0) ? "\(item.count)" : "")
                .font(Palette.font(10, weight: isToday ? .semibold : .regular))
                .foregroundStyle(isToday ? Palette.accent : Palette.text3)
            RoundedRectangle(cornerRadius: 3, style: .continuous)
                .fill(barColor)
                .frame(width: barWidth, height: barHeight)
            // 密集时只标第一天与今天，中间留空。
            Text(dateLabel(item.day, isToday: isToday, isFirst: isFirst))
                .font(Palette.font(10))
                .foregroundStyle(isToday ? Palette.accent : Palette.text3)
        }
        .frame(maxWidth: .infinity)
    }

    private func dateLabel(_ day: Date, isToday: Bool, isFirst: Bool) -> String {
        if isToday { return "今天" }
        if !dense { return ReviewTime.weekdayName(day) }
        return isFirst ? DayBarFormat.dayNumber.string(from: day) : ""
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
                                    .fill(Palette.accent)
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

// MARK: - 时间文案

private enum ReviewTime {
    static var monthDay: DateFormatter { DayBarFormat.monthDay }
    static var stampFormat: DateFormatter { DayBarFormat.stamp }
    static var weekdayFormat: DateFormatter { DayBarFormat.weekday }

    static func weekdayName(_ date: Date) -> String {
        DayBarFormat.weekdayName(date)
    }

    static func stampText(_ ms: Int64?) -> String {
        guard let date = Epoch.date(ms) else { return "—" }
        return stampFormat.string(from: date)
    }
}
