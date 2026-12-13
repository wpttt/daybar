import SwiftUI

// 「回顾与总结」（对齐 Windows 端 ReviewPage）。
//
// 所有统计都从 `client.tasks` 现算，不额外建表：
//   · KPI：完成数 / 逾期数 / 待办数
//   · 近 7 天完成柱状图（矩形自绘，Y 轴按峰值等比缩放）
//   · 时间分布环形图（Path.addArc 画弧段 + 图例）
//   · 最近完成的任务明细

struct ReviewView: View {
    @ObservedObject var client: DayBarClient

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                header
                kpiRow
                ReviewPanel("近 7 天完成", subtitle: "合计 \(weekTotal) 项") {
                    WeeklyBarChart(days: weekDays)
                }
                ReviewPanel("时间分布", subtitle: doneCount > 0 ? "共 \(doneCount) 项已完成" : nil) {
                    CategoryBreakdown(slices: categorySlices)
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
            Text("回顾与总结")
                .font(.system(size: 16, weight: .semibold))
                .foregroundStyle(Palette.text)
            Text("今天 · \(ReviewTime.monthDay.string(from: Date())) · 今日已完成 \(todayDone) 项")
                .font(.system(size: 11))
                .foregroundStyle(Palette.text3)
        }
    }

    private var kpiRow: some View {
        HStack(spacing: 10) {
            KPICard(value: doneCount, label: "已完成", tint: Palette.green, icon: "checkmark.circle")
            KPICard(value: overdueCount, label: "逾期", tint: Palette.red, icon: "exclamationmark.triangle")
            KPICard(value: pendingCount, label: "待办", tint: Palette.text2, icon: "list.bullet")
        }
    }

    // MARK: 统计

    private var doneTasks: [TaskDTO] { client.tasks.filter(\.isDone) }
    private var doneCount: Int { doneTasks.count }
    private var overdueCount: Int { client.tasks.filter(\.isOverdue).count }
    private var pendingCount: Int { client.tasks.filter { !$0.isDone }.count }

    /// 最近 7 天（含今天）每天完成的数量。
    private var weekDays: [DayCount] {
        let cal = Calendar.current
        let startOfToday = cal.startOfDay(for: Date())
        var result: [DayCount] = []
        for offset in stride(from: 6, through: 0, by: -1) {
            guard let day = cal.date(byAdding: .day, value: -offset, to: startOfToday),
                  let next = cal.date(byAdding: .day, value: 1, to: day)
            else { continue }
            let count = doneTasks.reduce(0) { partial, task in
                guard let at = Epoch.date(task.doneAt) else { return partial }
                return (at >= day && at < next) ? partial + 1 : partial
            }
            result.append(DayCount(day: day, count: count))
        }
        return result
    }

    private var weekTotal: Int { weekDays.reduce(0) { $0 + $1.count } }
    private var todayDone: Int { weekDays.last?.count ?? 0 }

    /// 按分类统计已完成任务；固定顺序 工作/学习/生活/个人，其余按名字排在后面。
    private var categorySlices: [CategorySlice] {
        var counts: [String: Int] = [:]
        for task in doneTasks { counts[task.category, default: 0] += 1 }

        let known = ["工作", "学习", "生活", "个人"]
        var result: [CategorySlice] = []
        for name in known {
            if let count = counts[name], count > 0 {
                result.append(CategorySlice(name: name, count: count))
            }
        }
        let extras = counts.keys.filter { !known.contains($0) }.sorted()
        for name in extras {
            if let count = counts[name], count > 0 {
                result.append(CategorySlice(name: name, count: count))
            }
        }
        return result
    }

    private var recentDone: [TaskDTO] {
        let sorted = doneTasks
            .filter { $0.doneAt != nil }
            .sorted { ($0.doneAt ?? 0) > ($1.doneAt ?? 0) }
        return Array(sorted.prefix(8))
    }

    // MARK: 明细表

    @ViewBuilder
    private var detailTable: some View {
        if recentDone.isEmpty {
            Text("还没有已完成的任务")
                .font(.system(size: 11))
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
                .font(.system(size: 10))
                .foregroundStyle(Palette.text3)
                .padding(.bottom, 6)

                ForEach(recentDone) { task in
                    HStack(spacing: 8) {
                        CategoryDot(category: task.category, size: 7)
                        Text(task.title)
                            .font(.system(size: 12))
                            .foregroundStyle(Palette.text)
                            .lineLimit(1)
                        Spacer(minLength: 8)
                        Text(ReviewTime.stampText(task.doneAt))
                            .font(.system(size: 11))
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

// MARK: - KPI 卡片

private struct KPICard: View {
    let value: Int
    let label: String
    let tint: Color
    let icon: String

    var body: some View {
        HStack(spacing: 10) {
            Image(systemName: icon)
                .font(.system(size: 14, weight: .medium))
                .foregroundStyle(tint)
                .frame(width: 30, height: 30)
                .background(Circle().fill(tint.opacity(0.18)))

            VStack(alignment: .leading, spacing: 1) {
                Text("\(value)")
                    .font(.system(size: 22, weight: .semibold, design: .rounded))
                    .foregroundStyle(tint)
                Text(label)
                    .font(.system(size: 11))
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
                    .font(.system(size: 12, weight: .semibold))
                    .foregroundStyle(Palette.text)
                if let subtitle {
                    Text(subtitle)
                        .font(.system(size: 10))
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

// MARK: - 近 7 天柱状图

private struct DayCount: Identifiable {
    let day: Date
    let count: Int
    var id: Date { day }
}

/// 纯矩形自绘：每根柱子高度 = 当天数量 / 峰值 × 基准高度，柱顶标数字。
private struct WeeklyBarChart: View {
    let days: [DayCount]

    private var peak: Int { max(1, days.map(\.count).max() ?? 0) }

    var body: some View {
        HStack(alignment: .bottom, spacing: 12) {
            ForEach(days) { item in
                column(for: item)
            }
        }
        .frame(maxWidth: .infinity)
    }

    private func column(for item: DayCount) -> some View {
        let isToday = Calendar.current.isDateInToday(item.day)
        let ratio = CGFloat(item.count) / CGFloat(peak)
        let barHeight: CGFloat = item.count == 0 ? 2 : max(6, 78 * ratio)
        let barColor: Color = item.count == 0
            ? Palette.line
            : (isToday ? Palette.accent : Palette.accent.opacity(0.35))

        return VStack(spacing: 4) {
            Text("\(item.count)")
                .font(.system(size: 10, weight: isToday ? .semibold : .regular))
                .foregroundStyle(isToday ? Palette.accent : Palette.text3)
            RoundedRectangle(cornerRadius: 3, style: .continuous)
                .fill(barColor)
                .frame(width: 20, height: barHeight)
            Text(isToday ? "今天" : ReviewTime.weekdayName(item.day))
                .font(.system(size: 10))
                .foregroundStyle(isToday ? Palette.accent : Palette.text3)
        }
        .frame(maxWidth: .infinity)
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
                .font(.system(size: 11))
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
                    .font(.system(size: 18, weight: .semibold, design: .rounded))
                    .foregroundStyle(Palette.text)
                Text("已完成")
                    .font(.system(size: 10))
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
                        .font(.system(size: 11))
                        .foregroundStyle(Palette.text2)
                    Spacer(minLength: 12)
                    Text("\(slice.count)")
                        .font(.system(size: 11, weight: .medium))
                        .foregroundStyle(Palette.text)
                    Text(percentText(slice))
                        .font(.system(size: 10))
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

// MARK: - 时间文案

private enum ReviewTime {
    static let monthDay = formatter("M月d日")
    static let stampFormat = formatter("M月d日 HH:mm")
    static let weekdayFormat = formatter("EEE")

    private static func formatter(_ format: String) -> DateFormatter {
        let f = DateFormatter()
        f.locale = Locale(identifier: "zh_CN")
        f.dateFormat = format
        return f
    }

    static func weekdayName(_ date: Date) -> String {
        weekdayFormat.string(from: date)
    }

    static func stampText(_ ms: Int64?) -> String {
        guard let date = Epoch.date(ms) else { return "—" }
        return stampFormat.string(from: date)
    }
}
