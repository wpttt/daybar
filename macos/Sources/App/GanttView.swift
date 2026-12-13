import SwiftUI

// DayBar 甘特图 —— 与 Windows 端 GanttChart 功能对等。
//
// 横轴在底部（与 Windows 端一致）；固定 42 天（6 周）时间窗，从 rangeStart 起算，
// 整窗铺满可用宽度，所以「滚动」表现为拖动平移时间窗（DragGesture，按整天对齐），
// 不用 ScrollView 是为了让竖向布局随窗口自适应、也不和纵向滚动打架。
//
// 一个任务一条横条：起点 = startAt（缺省 = dueAt 前一天），终点 = dueAt；
// 没有截止时间的任务只画一个小方点。按分类分组，组间留间距。

struct GanttChartView: View {
    @ObservedObject var client: DayBarClient
    /// 当前视窗左端日期，可左右滚动/拖动改变
    @Binding var rangeStart: Date

    /// 拖动开始时的锚点，避免每次 onChanged 都在已更新的 rangeStart 上累加
    @State private var dragBase: Date?

    private let cal = Calendar.current
    private let windowDays = 42
    private let categoryOrder = ["工作", "学习", "生活", "个人"]

    // MARK: - 主体

    var body: some View {
        VStack(spacing: 0) {
            topBar
            GeometryReader { geo in
                let m = metrics(for: geo.size)
                canvas(m)
                    .clipShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
                    .contentShape(Rectangle())
                    .gesture(dragGesture(dayWidth: m.dayW))
            }
            .padding(.horizontal, 10)
            .padding(.bottom, 10)
        }
        .background(Palette.card, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 12, style: .continuous)
                .strokeBorder(Palette.line, lineWidth: 1)
        )
    }

    private var topBar: some View {
        HStack(spacing: 8) {
            Text(rangeText)
                .font(.system(size: 11))
                .foregroundStyle(Palette.text3)
                .lineLimit(1)

            Spacer(minLength: 8)

            Button {
                rangeStart = cal.startOfDay(for: Date())
            } label: {
                HStack(spacing: 3) {
                    Image(systemName: "scope")
                    Text("今天")
                }
                .font(.system(size: 11, weight: .medium))
                .foregroundStyle(Palette.accent)
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .help("把时间窗移回今天")
        }
        .padding(.horizontal, 12)
        .padding(.top, 9)
        .padding(.bottom, 7)
    }

    private var rangeText: String {
        let start = cal.startOfDay(for: rangeStart)
        let end = cal.date(byAdding: .day, value: windowDays - 1, to: start) ?? start
        return "\(GanttFmt.short.string(from: start)) – \(GanttFmt.short.string(from: end)) · \(windowDays) 天"
    }

    // MARK: - 几何

    private struct Metrics {
        let width: CGFloat
        let height: CGFloat
        let padL: CGFloat
        let padR: CGFloat
        let axisY: CGFloat
        let dayW: CGFloat
        let base: Date
    }

    private func metrics(for size: CGSize) -> Metrics {
        let padL: CGFloat = 6
        let padR: CGFloat = 10
        let axisH: CGFloat = 30
        let axisY = max(40, size.height - axisH)
        let dayW = max(3, (size.width - padL - padR) / CGFloat(windowDays))
        return Metrics(
            width: size.width,
            height: size.height,
            padL: padL,
            padR: padR,
            axisY: axisY,
            dayW: dayW,
            base: cal.startOfDay(for: rangeStart)
        )
    }

    private func canvas(_ m: Metrics) -> some View {
        let chart = buildLayout(m)
        return ZStack(alignment: .topLeading) {
            gridLayer(m)
            todayLayer(m)
            groupLayer(chart.groups)
            barsLayer(chart.bars)
            axisLayer(m)

            if chart.bars.isEmpty {
                Text("这段时间没有安排任务；左右拖动可平移时间轴。")
                    .font(.system(size: 11))
                    .foregroundStyle(Palette.text3)
                    .position(x: m.width / 2, y: m.axisY / 2)
            }
        }
        .frame(width: m.width, height: m.height, alignment: .topLeading)
        .background(Palette.bg)
    }

    // MARK: - 图层

    private func gridLayer(_ m: Metrics) -> some View {
        ZStack(alignment: .topLeading) {
            ForEach(0...windowDays, id: \.self) { i in
                Rectangle()
                    .fill(isWeekend(offset: i, base: m.base)
                          ? Palette.text3.opacity(0.16)
                          : Palette.line.opacity(0.8))
                    .frame(width: 1, height: m.axisY)
                    .offset(x: m.padL + CGFloat(i) * m.dayW, y: 0)
            }
            Rectangle()
                .fill(Palette.line)
                .frame(width: m.width, height: 1)
                .offset(y: m.axisY)
        }
    }

    private func todayLayer(_ m: Metrics) -> some View {
        let idx = todayIndex(m)
        return ZStack(alignment: .topLeading) {
            if idx >= 0 && idx <= windowDays - 1 {
                let x = m.padL + CGFloat(idx) * m.dayW
                Path { p in
                    p.move(to: CGPoint(x: x, y: 0))
                    p.addLine(to: CGPoint(x: x, y: m.axisY))
                }
                .stroke(Palette.red, style: StrokeStyle(lineWidth: 1.4, dash: [5, 4]))

                Text("今天")
                    .font(.system(size: 10, weight: .semibold))
                    .foregroundStyle(Palette.red)
                    .fixedSize()
                    .position(x: min(max(x, 16), m.width - 16), y: m.axisY + 15)
            }
        }
    }

    private func groupLayer(_ groups: [GroupTag]) -> some View {
        ZStack(alignment: .topLeading) {
            ForEach(groups) { g in
                HStack(spacing: 5) {
                    CategoryDot(category: g.name, size: 6)
                    Text("\(g.name) · \(g.count)")
                        .font(.system(size: 9.5, weight: .semibold))
                        .foregroundStyle(Palette.text3)
                }
                .fixedSize()
                .offset(x: 8, y: g.y)
            }
        }
    }

    private func barsLayer(_ bars: [BarBox]) -> some View {
        ZStack(alignment: .topLeading) {
            ForEach(bars) { b in
                barView(b)
                    .offset(x: b.x, y: b.y)
            }
        }
    }

    @ViewBuilder
    private func barView(_ b: BarBox) -> some View {
        let color = Palette.category(b.category)
        if b.isPoint {
            HStack(spacing: 5) {
                RoundedRectangle(cornerRadius: 3, style: .continuous)
                    .fill(color.opacity(b.done ? 0.4 : 1))
                    .frame(width: b.width, height: b.height)
                if b.showsLabel {
                    // 方点右侧的标题只用正文色，避免彩色底上的白字溢出到网格上
                    Text(b.title)
                        .font(.system(size: 10))
                        .foregroundStyle(Palette.text2)
                        .lineLimit(1)
                }
            }
            .fixedSize()
            .help("\(b.title)（无截止时间）")
        } else {
            RoundedRectangle(cornerRadius: 4, style: .continuous)
                .fill(color.opacity(b.done ? 0.4 : 1))
                .frame(width: b.width, height: b.height)
                .overlay(alignment: .leading) {
                    if b.showsLabel {
                        Text(b.title)
                            .font(.system(size: 10, weight: .medium))
                            .foregroundStyle(Color.white)
                            .lineLimit(1)
                            .padding(.leading, 6)
                    }
                }
                .help(b.title)
        }
    }

    private func axisLayer(_ m: Metrics) -> some View {
        let step = max(1, Int((44 / m.dayW).rounded(.up)))
        let tIdx = todayIndex(m)
        return ZStack(alignment: .topLeading) {
            ForEach(Array(stride(from: 0, to: windowDays, by: step)), id: \.self) { i in
                if i != tIdx {
                    let d = cal.date(byAdding: .day, value: i, to: m.base) ?? m.base
                    Text(axisLabel(d))
                        .font(.system(size: 10))
                        .foregroundStyle(cal.component(.day, from: d) == 1 ? Palette.text2 : Palette.text3)
                        .fixedSize()
                        .position(x: m.padL + (CGFloat(i) + 0.5) * m.dayW, y: m.axisY + 15)
                }
            }
        }
    }

    private func axisLabel(_ d: Date) -> String {
        cal.component(.day, from: d) == 1
            ? "\(cal.component(.month, from: d)) 月"
            : GanttFmt.short.string(from: d)
    }

    // MARK: - 布局计算

    private struct BarBox: Identifiable {
        let id: String
        let title: String
        let category: String
        let x: CGFloat
        let y: CGFloat
        let width: CGFloat
        let height: CGFloat
        let isPoint: Bool
        let showsLabel: Bool
        let done: Bool
    }

    private struct GroupTag: Identifiable {
        let name: String
        let count: Int
        let y: CGFloat
        var id: String { name }
    }

    private struct ChartLayout {
        var bars: [BarBox] = []
        var groups: [GroupTag] = []
    }

    private func buildLayout(_ m: Metrics) -> ChartLayout {
        func dayOffset(_ d: Date) -> Int {
            cal.dateComponents([.day], from: m.base, to: cal.startOfDay(for: d)).day ?? 0
        }
        func xOf(_ offset: Int) -> CGFloat {
            m.padL + CGFloat(offset) * m.dayW
        }

        var entries: [(task: TaskDTO, from: Int, to: Int, isPoint: Bool)] = []
        for t in client.tasks {
            if t.hasDeadline {
                guard let due = t.deadline else { continue }
                let startRaw = t.start ?? due.addingTimeInterval(-86_400)
                let i0 = dayOffset(startRaw)
                let i1 = max(i0, dayOffset(due))
                guard i1 >= 0 && i0 <= windowDays - 1 else { continue }
                entries.append((t, i0, i1, false))
            } else {
                // 没有截止时间：只在开始那天画一个小方点
                guard let anyDay = t.start ?? t.soft ?? t.deadline else { continue }
                let i = dayOffset(anyDay)
                guard i >= 0 && i <= windowDays - 1 else { continue }
                entries.append((t, i, i, true))
            }
        }
        guard !entries.isEmpty else { return ChartLayout() }

        func rank(_ category: String) -> Int {
            categoryOrder.firstIndex(of: category) ?? categoryOrder.count
        }

        let grouped = Dictionary(grouping: entries) { $0.task.category }
        let keys = grouped.keys.sorted { a, b in
            let ra = rank(a), rb = rank(b)
            return ra != rb ? ra < rb : a < b
        }

        let labelH: CGFloat = 14
        let gapAfterGroup: CGFloat = 7
        let available = m.axisY - 4 - CGFloat(keys.count) * (labelH + gapAfterGroup)
        let rowH = max(14, min(30, available / CGFloat(max(1, entries.count))))

        var layout = ChartLayout()
        var y: CGFloat = 2

        outer: for key in keys {
            guard let list = grouped[key] else { continue }
            if y + labelH > m.axisY - 6 { break }
            layout.groups.append(GroupTag(name: key, count: list.count, y: y))
            y += labelH

            let sorted = list.sorted { a, b in
                a.from != b.from ? a.from < b.from : a.task.title < b.task.title
            }
            for e in sorted {
                if y + rowH > m.axisY - 2 { break outer }

                if e.isPoint {
                    let side = min(rowH - 2, 13)
                    layout.bars.append(BarBox(
                        id: "p\(e.task.id)",
                        title: e.task.title,
                        category: e.task.category,
                        x: max(xOf(e.from) + 2, m.padL),
                        y: y + (rowH - side) / 2,
                        width: side,
                        height: side,
                        isPoint: true,
                        showsLabel: true,
                        done: e.task.isDone
                    ))
                } else {
                    let sx = max(xOf(e.from) + 1, m.padL)
                    let ex = min(xOf(e.to + 1) - 2, m.width - m.padR)
                    let width = max(6, ex - sx)
                    // 10.5pt 中文约 11pt 宽，放不下就不画字（截断成「评…」比不画更难看）
                    let fits = width >= CGFloat(e.task.title.count) * 10.5 + 14
                    layout.bars.append(BarBox(
                        id: "b\(e.task.id)",
                        title: e.task.title,
                        category: e.task.category,
                        x: sx,
                        y: y + 2,
                        width: width,
                        height: max(10, rowH - 4),
                        isPoint: false,
                        showsLabel: fits,
                        done: e.task.isDone
                    ))
                }
                y += rowH
            }
            y += gapAfterGroup
        }
        return layout
    }

    // MARK: - 辅助

    private func isWeekend(offset: Int, base: Date) -> Bool {
        guard let d = cal.date(byAdding: .day, value: offset, to: base) else { return false }
        let wd = cal.component(.weekday, from: d)
        return wd == 1 || wd == 7
    }

    private func todayIndex(_ m: Metrics) -> Int {
        cal.dateComponents([.day], from: m.base, to: cal.startOfDay(for: Date())).day ?? -9_999
    }

    // MARK: - 拖动平移

    private func dragGesture(dayWidth: CGFloat) -> some Gesture {
        DragGesture(minimumDistance: 1)
            .onChanged { value in
                if dragBase == nil { dragBase = cal.startOfDay(for: rangeStart) }
                guard let base = dragBase else { return }
                // 向左拖 = 看更早（与 Windows 端手感一致）
                let steps = Int((-value.translation.width / max(4, dayWidth)).rounded())
                guard let moved = cal.date(byAdding: .day, value: steps, to: base) else { return }
                if !cal.isDate(moved, inSameDayAs: rangeStart) {
                    rangeStart = moved
                }
            }
            .onEnded { _ in
                dragBase = nil
            }
    }
}

// MARK: - 日期格式

private enum GanttFmt {
    static let short: DateFormatter = {
        let f = DateFormatter()
        f.locale = Locale(identifier: "zh_CN")
        f.dateFormat = "M/d"
        return f
    }()
}
