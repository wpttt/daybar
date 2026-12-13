import SwiftUI

// DayBar 月历视图 —— 与 Windows 端 MonthCalendar 功能对等。
//
// 列序按 Calendar.current.firstWeekday 排布（系统默认周日起，可在「系统设置 › 通用 › 语言与地区」里改）。
// 跨天任务在它经历的每一天都画一段横条，只有真正的首日/末日那一段做圆角，视觉上是一根连着的条；
// 单日任务和「只有开始没有截止」的任务收成分类色圆点（最多 4 个，其余折成 +N）。
//
// 交互：单击某天 = 选中；双击空白格 = 以该天新建任务；单击任务条 = 打开编辑器；
// 右侧列出选中日的任务，可直接勾选完成。

struct CalendarMonthView: View {
    @ObservedObject var client: DayBarClient
    @Binding var selectedDate: Date
    /// 双击空白格新建任务，回调传入该格日期
    var onCreateTask: (Date) -> Void
    /// 点击某条任务打开编辑器
    var onEditTask: (TaskDTO) -> Void

    /// 当前展示月份里的任意一天（用来推导月首与 6 周网格）。
    @State private var anchor: Date = Calendar.current.startOfDay(for: Date())

    private let cal = Calendar.current
    private let panelWidth: CGFloat = 248

    // MARK: - 主体

    var body: some View {
        VStack(spacing: 0) {
            header
            weekdayHeader
            HStack(alignment: .top, spacing: 12) {
                monthGrid
                dayPanel
                    .frame(width: panelWidth)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .padding(16)
        .background(Palette.bg)
        .onAppear { syncAnchor() }
        .onChange(of: selectedDate) { _, _ in syncAnchor() }
    }

    // MARK: - 顶部导航

    private var header: some View {
        HStack(spacing: 8) {
            navButton("chevron.left", help: "上个月") { shiftMonth(-1) }

            Text(CalFmt.month.string(from: monthStart))
                .font(.system(size: 16, weight: .semibold))
                .foregroundStyle(Palette.text)
                .frame(minWidth: 110, alignment: .leading)

            navButton("chevron.right", help: "下个月") { shiftMonth(1) }

            Button("今天") { jumpToToday() }
                .buttonStyle(.plain)
                .font(.system(size: 11.5, weight: .medium))
                .foregroundStyle(Palette.accent)
                .padding(.horizontal, 9)
                .padding(.vertical, 4)
                .background(Palette.accent.opacity(0.10), in: Capsule())
                .padding(.leading, 2)

            Spacer(minLength: 12)

            Text(summaryText)
                .font(.system(size: 11))
                .foregroundStyle(Palette.text3)
                .lineLimit(1)
        }
        .padding(.bottom, 10)
    }

    private func navButton(_ symbol: String, help: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: symbol)
                .font(.system(size: 11, weight: .semibold))
                .frame(width: 22, height: 22)
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .foregroundStyle(Palette.text2)
        .help(help)
    }

    private var summaryText: String {
        let pending = client.tasks.filter { !$0.isDone }.count
        let overdue = client.tasks.filter(\.isOverdue).count
        return "共 \(pending) 项待办 · 逾期 \(overdue) 项"
    }

    // MARK: - 星期头

    private var weekdayHeader: some View {
        HStack(spacing: 1) {
            ForEach(Array(orderedWeekdaySymbols.enumerated()), id: \.offset) { _, name in
                Text(name)
                    .font(.system(size: 11, weight: .medium))
                    .foregroundStyle(Palette.text3)
                    .frame(maxWidth: .infinity)
            }
        }
        .padding(.bottom, 5)
    }

    // MARK: - 月网格

    private var monthGrid: some View {
        VStack(spacing: 1) {
            ForEach(0..<6, id: \.self) { row in
                HStack(spacing: 1) {
                    ForEach(0..<7, id: \.self) { col in
                        dayCell(gridDays[row * 7 + col])
                    }
                }
                .frame(maxHeight: .infinity)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(Palette.line)
        .clipShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .strokeBorder(Palette.line, lineWidth: 1)
        )
    }

    private func dayCell(_ day: Date) -> some View {
        let inMonth = cal.isDate(day, equalTo: monthStart, toGranularity: .month)
        let isToday = cal.isDateInToday(day)
        let isSelected = cal.isDate(day, inSameDayAs: selectedDate)
        let barsHere = inMonth ? bars(on: day) : []
        let dotsHere = inMonth ? dots(on: day) : []

        return VStack(alignment: .leading, spacing: 3) {
            dayNumber(day, isToday: isToday, inMonth: inMonth)

            if !dotsHere.isEmpty {
                dotsRow(dotsHere)
            }

            ForEach(barsHere.prefix(2)) { span in
                barStrip(span, day: day)
            }

            if barsHere.count > 2 {
                Text("+\(barsHere.count - 2)")
                    .font(.system(size: 9, weight: .medium))
                    .foregroundStyle(Palette.text3)
                    .padding(.leading, 4)
            }

            Spacer(minLength: 0)
        }
        .padding(.horizontal, 5)
        .padding(.vertical, 4)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .background(cellBackground(inMonth: inMonth, isToday: isToday))
        .overlay(
            Rectangle()
                .strokeBorder(isSelected ? Palette.accent : Color.clear, lineWidth: 1.5)
        )
        .contentShape(Rectangle())
        .onTapGesture(count: 2) { onCreateTask(day) }
        .onTapGesture { selectedDate = day }
    }

    private func dayNumber(_ day: Date, isToday: Bool, inMonth: Bool) -> some View {
        Text("\(cal.component(.day, from: day))")
            .font(.system(size: 11, weight: isToday ? .bold : .regular))
            .foregroundStyle(isToday ? Color.white : (inMonth ? Palette.text2 : Palette.text3.opacity(0.7)))
            .padding(.horizontal, 5)
            .padding(.vertical, 1)
            .background(
                Capsule(style: .continuous)
                    .fill(isToday ? Palette.accent : Color.clear)
            )
    }

    private func cellBackground(inMonth: Bool, isToday: Bool) -> Color {
        if isToday { return Palette.accent.opacity(0.06) }
        return inMonth ? Palette.card : Palette.grayLight.opacity(0.45)
    }

    private func dotsRow(_ tasks: [TaskDTO]) -> some View {
        HStack(spacing: 3) {
            ForEach(tasks.prefix(4)) { t in
                CategoryDot(category: t.category, size: 6)
                    .help(t.title)
            }
            if tasks.count > 4 {
                Text("+\(tasks.count - 4)")
                    .font(.system(size: 8.5, weight: .medium))
                    .foregroundStyle(Palette.text3)
            }
            Spacer(minLength: 0)
        }
        .frame(height: 6)
    }

    /// 一格里的那段任务条：整条任务在首日/末日才做圆角，中间段是直角矩形，跨格拼起来就是一条。
    private func barStrip(_ span: TaskSpan, day: Date) -> some View {
        let startsHere = cal.isDate(span.from, inSameDayAs: day)
        let endsHere = cal.isDate(span.to, inSameDayAs: day)
        // 换行后的第一格补画标题，免得跨月/跨周的任务条整段没有字
        let isWeekStart = cal.component(.weekday, from: day) == cal.firstWeekday
        let showsTitle = startsHere || isWeekStart

        let shape = UnevenRoundedRectangle(
            topLeadingRadius: startsHere ? 4 : 0,
            bottomLeadingRadius: startsHere ? 4 : 0,
            bottomTrailingRadius: endsHere ? 4 : 0,
            topTrailingRadius: endsHere ? 4 : 0,
            style: .continuous
        )

        return shape
            .fill(Palette.category(span.task.category).opacity(span.task.isDone ? 0.38 : 0.95))
            .frame(maxWidth: .infinity)
            .frame(height: 14)
            .overlay(alignment: .leading) {
                if showsTitle {
                    Text(span.task.title)
                        .font(.system(size: 9.5, weight: .medium))
                        .foregroundStyle(Color.white)
                        .lineLimit(1)
                        .padding(.horizontal, 4)
                }
            }
            .clipShape(shape)
            .help("\(span.task.title)　\(rangeText(span))")
            .highPriorityGesture(TapGesture().onEnded { onEditTask(span.task) })
            // 任务条上双击也走编辑：否则会穿透到外层的「双击空白格新建」
            .highPriorityGesture(TapGesture(count: 2).onEnded { onEditTask(span.task) })
    }

    // MARK: - 选中日面板

    private var dayPanel: some View {
        let items = tasks(on: selectedDate)
        let pending = items.filter { !$0.isDone }
        let done = items.filter(\.isDone)

        return VStack(alignment: .leading, spacing: 0) {
            VStack(alignment: .leading, spacing: 2) {
                Text(CalFmt.day.string(from: selectedDate))
                    .font(.system(size: 13, weight: .semibold))
                    .foregroundStyle(Palette.text)
                Text(panelSubtitle(items: items, pending: pending))
                    .font(.system(size: 11))
                    .foregroundStyle(Palette.text3)
            }
            .padding(.bottom, 9)

            ScrollView {
                LazyVStack(alignment: .leading, spacing: 10) {
                    if !pending.isEmpty {
                        section("当天任务", pending)
                    }
                    if !done.isEmpty {
                        section("已完成", done)
                    }
                    if items.isEmpty {
                        emptyHint
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(.bottom, 8)
            }
        }
        .padding(12)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .background(Palette.card, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .strokeBorder(Palette.line, lineWidth: 1)
        )
    }

    private func panelSubtitle(items: [TaskDTO], pending: [TaskDTO]) -> String {
        if items.isEmpty { return "这天没有安排任务" }
        let prefix = cal.isDateInToday(selectedDate) ? "今天 · " : ""
        return "\(prefix)共 \(items.count) 项 · 待办 \(pending.count) 项"
    }

    private func section(_ title: String, _ items: [TaskDTO]) -> some View {
        VStack(alignment: .leading, spacing: 5) {
            Text("\(title) · \(items.count)")
                .font(.system(size: 10, weight: .semibold))
                .foregroundStyle(Palette.text3)
            ForEach(items) { t in
                taskRow(t)
            }
        }
    }

    private func taskRow(_ t: TaskDTO) -> some View {
        HStack(alignment: .top, spacing: 7) {
            DoneCheckbox(isDone: t.isDone) {
                Task { await client.toggleDone(t) }
            }
            VStack(alignment: .leading, spacing: 3) {
                Text(t.title)
                    .font(.system(size: 12, weight: .medium))
                    .foregroundStyle(t.isDone ? Palette.text3 : Palette.text)
                    .strikethrough(t.isDone, color: Palette.text3)
                    .lineLimit(2)
                HStack(spacing: 6) {
                    CategoryDot(category: t.category, size: 6)
                    Text(metaText(t))
                        .font(.system(size: 10))
                        .foregroundStyle(t.isOverdue ? Palette.red : Palette.text3)
                    PriorityLabel(priority: t.priority)
                }
            }
            Spacer(minLength: 0)
        }
        .padding(.vertical, 3)
        .contentShape(Rectangle())
        .onTapGesture { onEditTask(t) }
        .help(t.title)
    }

    private var emptyHint: some View {
        VStack(spacing: 6) {
            Image(systemName: "calendar.badge.plus")
                .font(.system(size: 18))
                .foregroundStyle(Palette.text3)
            Text("双击空白格新建任务")
                .font(.system(size: 11))
                .foregroundStyle(Palette.text3)
        }
        .frame(maxWidth: .infinity)
        .padding(.top, 24)
    }

    // MARK: - 日期与任务换算

    private var monthStart: Date {
        cal.date(from: cal.dateComponents([.year, .month], from: anchor)) ?? cal.startOfDay(for: anchor)
    }

    private var gridStart: Date {
        let weekday = cal.component(.weekday, from: monthStart)
        let offset = (weekday - cal.firstWeekday + 7) % 7
        return cal.date(byAdding: .day, value: -offset, to: monthStart) ?? monthStart
    }

    /// 6 行 × 7 列，行数固定，避免月份切换时整体跳动。
    private var gridDays: [Date] {
        (0..<42).compactMap { cal.date(byAdding: .day, value: $0, to: gridStart) }
    }

    private var orderedWeekdaySymbols: [String] {
        let all = ["日", "一", "二", "三", "四", "五", "六"]
        return (0..<7).map { all[(cal.firstWeekday - 1 + $0) % 7] }
    }

    /// 把一个任务折算成日历上的区间；没有任何时间信息的任务只在面板「待安排」里出现，不上网格。
    private struct TaskSpan: Identifiable {
        let task: TaskDTO
        let from: Date
        let to: Date
        let isMultiDay: Bool
        var id: Int64 { task.id }
    }

    private var spans: [TaskSpan] {
        client.tasks.compactMap { t in
            let start = t.start.map { cal.startOfDay(for: $0) }
            let due = t.deadline.map { cal.startOfDay(for: $0) }
            guard let anyDay = start ?? due else { return nil }
            let from = min(anyDay, due ?? anyDay)
            let to = max(anyDay, due ?? anyDay)
            let isMultiDay = t.hasDeadline && start != nil && due != nil && from < to
            return TaskSpan(task: t, from: from, to: to, isMultiDay: isMultiDay)
        }
    }

    private func bars(on day: Date) -> [TaskSpan] {
        spans
            .filter { $0.isMultiDay && $0.from <= day && day <= $0.to }
            .sorted { a, b in
                if a.from != b.from { return a.from < b.from }
                if a.task.priority != b.task.priority { return a.task.priority < b.task.priority }
                return a.task.title < b.task.title
            }
    }

    private func dots(on day: Date) -> [TaskDTO] {
        spans
            .filter { !$0.isMultiDay && $0.from == day }
            .sorted { a, b in
                if a.task.isDone != b.task.isDone { return !a.task.isDone }
                if a.task.priority != b.task.priority { return a.task.priority < b.task.priority }
                return a.task.title < b.task.title
            }
            .map(\.task)
    }

    private func tasks(on day: Date) -> [TaskDTO] {
        spans
            .filter { $0.from <= day && day <= $0.to }
            .sorted { a, b in
                if a.task.isDone != b.task.isDone { return !a.task.isDone }
                if a.task.priority != b.task.priority { return a.task.priority < b.task.priority }
                return a.task.title < b.task.title
            }
            .map(\.task)
    }

    private func rangeText(_ span: TaskSpan) -> String {
        if cal.isDate(span.from, inSameDayAs: span.to) {
            return CalFmt.short.string(from: span.from)
        }
        return "\(CalFmt.short.string(from: span.from)) – \(CalFmt.short.string(from: span.to))"
    }

    private func metaText(_ t: TaskDTO) -> String {
        if t.hasDeadline, let due = t.deadline {
            if let start = t.start, !cal.isDate(start, inSameDayAs: due) {
                return "\(CalFmt.short.string(from: start)) – \(CalFmt.short.string(from: due))"
            }
            return "截止 \(CalFmt.short.string(from: due))"
        }
        if let start = t.start {
            return "开始 \(CalFmt.short.string(from: start))"
        }
        return "待安排"
    }

    // MARK: - 动作

    private func syncAnchor() {
        if !cal.isDate(anchor, equalTo: selectedDate, toGranularity: .month) {
            anchor = cal.startOfDay(for: selectedDate)
        }
    }

    private func shiftMonth(_ delta: Int) {
        guard let target = cal.date(byAdding: .month, value: delta, to: monthStart) else { return }
        anchor = target
        // 选中日跟着走：保持「日」不变，遇到 2 月/小月自动落在月末
        let day = cal.component(.day, from: selectedDate)
        let moved = cal.date(byAdding: .day, value: day - 1, to: target) ?? target
        selectedDate = cal.startOfDay(for: moved)
    }

    private func jumpToToday() {
        let today = cal.startOfDay(for: Date())
        anchor = today
        selectedDate = today
    }
}

// MARK: - 日期格式

/// 固定中文格式，避免跟随系统语言变成英文月份。
private enum CalFmt {
    static let month: DateFormatter = make("yyyy 年 M 月")
    static let day: DateFormatter = make("M 月 d 日 EEEE")
    static let short: DateFormatter = make("M/d")

    private static func make(_ format: String) -> DateFormatter {
        let f = DateFormatter()
        f.locale = Locale(identifier: "zh_CN")
        f.dateFormat = format
        return f
    }
}
