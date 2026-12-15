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
    /// 上一次点击的格子和时刻：用来自己判双击（避免 SwiftUI 的双击判定拖慢单击）。
    @State private var lastTapDay: Date?
    @State private var lastTapAt: Date?

    private let cal = Calendar.current
    private let panelWidth: CGFloat = 248
    /// 星期行与右侧标题行共用的高度。
    ///
    /// 两者必须一样高：右边的日期标题才会和星期头落在同一条线上；
    /// 而下面那行的卡片顶又会和月格顶对齐。
    private let headerRowHeight: CGFloat = 20

    // MARK: - 主体

    var body: some View {
        // 索引只建一次：原来每个格子都要重新遍历一遍全部任务算 spans，
        // 42 个格子就是 80+ 次全量扫描 —— 点一下日期要等它算完才动，
        // 表现就是「不跟手」。这里改成每次渲染算一次、之后查字典。
        let index = buildIndex()

        return VStack(spacing: 0) {
            header
            HStack(alignment: .top, spacing: 12) {
                // 星期头必须和格子在同一个 HStack 里，宽度才会一致。
                // 放在外面的话它会横跨整个内容区（含右侧面板），必然对不齐。
                VStack(spacing: 0) {
                    weekdayHeader
                    monthGrid(index: index)
                }
                VStack(spacing: 0) {
                    // 日期标题单独一行：与星期头同一水平线
                    panelTitle
                    // 卡片：顶边与月格顶边对齐
                    dayPanel(index: index)
                }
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
                .font(Palette.font(16, weight: .semibold))
                .foregroundStyle(Palette.text)
                .frame(minWidth: 110, alignment: .leading)

            navButton("chevron.right", help: "下个月") { shiftMonth(1) }

            Button("今天") { jumpToToday() }
                .buttonStyle(.plain)
                .font(Palette.font(11.5, weight: .medium))
                .foregroundStyle(Palette.accent)
                .padding(.horizontal, 9)
                .padding(.vertical, 4)
                .background(Palette.accent.opacity(0.10), in: Capsule())
                .padding(.leading, 2)

            Spacer(minLength: 12)

            Text(summaryText)
                .font(Palette.font(11))
                .foregroundStyle(Palette.text3)
                .lineLimit(1)
        }
        .padding(.bottom, 10)
    }

    private func navButton(_ symbol: String, help: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: symbol)
                .font(Palette.font(11, weight: .semibold))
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
                    .font(Palette.font(11, weight: .medium))
                    .foregroundStyle(Palette.text3)
                    .frame(maxWidth: .infinity)
            }
        }
        // 固定高度：右边那一行的日期标题要跟这一行对齐
        .frame(height: headerRowHeight)
    }

    /// 右侧面板的标题行：与星期头同一水平线。
    private var panelTitle: some View {
        HStack(spacing: 6) {
            Text(CalFmt.day.string(from: selectedDay))
                .font(Palette.font(13, weight: .semibold))
                .foregroundStyle(Palette.text)
                .lineLimit(1)
            Spacer(minLength: 0)
        }
        .frame(height: headerRowHeight)
    }

    // MARK: - 月网格

    private func monthGrid(index: DayIndex) -> some View {
        VStack(spacing: 1) {
            ForEach(0..<6, id: \.self) { row in
                HStack(spacing: 1) {
                    ForEach(0..<7, id: \.self) { col in
                        dayCell(gridDays[row * 7 + col], index: index)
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

    private func dayCell(_ day: Date, index: DayIndex) -> some View {
        let inMonth = cal.isDate(day, equalTo: monthStart, toGranularity: .month)
        let isToday = cal.isDateInToday(day)
        let isSelected = cal.isDate(day, inSameDayAs: selectedDate)
        let barsHere = inMonth ? (index.bars[day] ?? []) : []
        let dotsHere = inMonth ? (index.dots[day] ?? []) : []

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
                    .font(Palette.font(9, weight: .medium))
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
        // 单击选日期 + 双击空白格新建。
        // 这里没有用 `.onTapGesture(count: 2)` + `.onTapGesture` 的组合：
        // 两个不同次数的手势挂在同一个 view 上时，SwiftUI 要先判定是不是双击，
        // 单击就会等一等再响应——正是「点格子不跟手」的原因。
        // 改成自己记时间戳：单击立刻生效，双击在第二次点击时补建任务。
        .onTapGesture { handleTap(on: day) }
    }

    private func handleTap(on day: Date) {
        let now = Date()
        if let last = lastTapDay, let at = lastTapAt,
           now.timeIntervalSince(at) < 0.4,
           cal.isDate(last, inSameDayAs: day) {
            lastTapDay = nil
            lastTapAt = nil
            selectedDate = day
            onCreateTask(day)
            return
        }
        lastTapDay = day
        lastTapAt = now
        selectedDate = day
    }

    private func dayNumber(_ day: Date, isToday: Bool, inMonth: Bool) -> some View {
        Text("\(cal.component(.day, from: day))")
            .font(Palette.font(11, weight: isToday ? .bold : .regular))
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
                    .font(Palette.font(8.5, weight: .medium))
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
                        .font(Palette.font(9.5, weight: .medium))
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

    private func dayPanel(index: DayIndex) -> some View {
        let items = tasks(on: selectedDay, in: index)
        let pending = items.filter { !$0.isDone }
        let done = items.filter(\.isDone)

        return ScrollView {
            LazyVStack(alignment: .leading, spacing: 10) {
                // 副标题跟着列表一起进卡片：卡片顶要跟月格顶对齐，
                // 卡片上方那一行留给日期标题（跟星期头齐平）。
                Text(panelSubtitle(items: items, pending: pending))
                    .font(Palette.font(11))
                    .foregroundStyle(Palette.text3)
                    .frame(maxWidth: .infinity, alignment: .leading)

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
            .padding(12)
            .padding(.bottom, 8)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .background(Palette.card, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .strokeBorder(Palette.line, lineWidth: 1)
        )
    }

    private func panelSubtitle(items: [TaskDTO], pending: [TaskDTO]) -> String {
        if items.isEmpty { return "这天没有安排任务" }
        let prefix = cal.isDateInToday(selectedDay) ? "今天 · " : ""
        return "\(prefix)共 \(items.count) 项 · 待办 \(pending.count) 项"
    }

    private func section(_ title: String, _ items: [TaskDTO]) -> some View {
        VStack(alignment: .leading, spacing: 5) {
            Text("\(title) · \(items.count)")
                .font(Palette.font(10, weight: .semibold))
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
                    .font(Palette.font(12, weight: .medium))
                    .foregroundStyle(t.isDone ? Palette.text3 : Palette.text)
                    .strikethrough(t.isDone, color: Palette.text3)
                    .lineLimit(2)
                HStack(spacing: 6) {
                    CategoryDot(category: t.category, size: 6)
                    Text(metaText(t))
                        .font(Palette.font(10))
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
                .font(Palette.font(18))
                .foregroundStyle(Palette.text3)
            Text("双击空白格新建任务")
                .font(Palette.font(11))
                .foregroundStyle(Palette.text3)
        }
        .frame(maxWidth: .infinity)
        .padding(.top, 24)
    }

    // MARK: - 日期与任务换算

    /// 选中日一律按「天」取整。
    ///
    /// 之前直接用 selectedDate（带时分秒）去比任务区间，而任务区间也是按天取的，
    /// 于是「今天下午 3 点」比「今天 0 点」大 → 当天的任务一条都匹配不上，
    /// 右侧面板永远是空的。现在统一取整到当天 0 点。
    private var selectedDay: Date {
        cal.startOfDay(for: selectedDate)
    }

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

    /// 全部任务折算成日期区间（保留原来的语义：没有时间信息的任务不上网格）。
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

    /// 一次渲染用的日索引：按天查任务，避免每个格子都全量扫一遍任务表。
    private struct DayIndex {
        /// 多天任务条：某一天上要画的所有横条
        var bars: [Date: [TaskSpan]] = [:]
        /// 单天任务圆点
        var dots: [Date: [TaskDTO]] = [:]
        /// 全部区间（右侧面板按天筛选用）
        var all: [TaskSpan] = []
    }

    /// 建索引：每次渲染算一次（O(任务数)），之后每个格子都是 O(1) 查表。
    private func buildIndex() -> DayIndex {
        var index = DayIndex()
        for span in spans {
            index.all.append(span)
            if span.isMultiDay {
                // 横条要铺满它经过的每一天，登记到每一天上。
                var day = span.from
                var guardCount = 0
                while day <= span.to && guardCount < 400 {
                    index.bars[day, default: []].append(span)
                    guard let next = cal.date(byAdding: .day, value: 1, to: day) else { break }
                    day = next
                    guardCount += 1
                }
            } else {
                index.dots[span.from, default: []].append(span.task)
            }
        }

        let barDays = Array(index.bars.keys)
        for day in barDays {
            index.bars[day] = (index.bars[day] ?? []).sorted { a, b in
                if a.from != b.from { return a.from < b.from }
                if a.task.priority != b.task.priority { return a.task.priority < b.task.priority }
                return a.task.title < b.task.title
            }
        }
        let dotDays = Array(index.dots.keys)
        for day in dotDays {
            index.dots[day] = (index.dots[day] ?? []).sorted { a, b in
                if a.isDone != b.isDone { return !a.isDone }
                if a.priority != b.priority { return a.priority < b.priority }
                return a.title < b.title
            }
        }
        return index
    }

    private func tasks(on day: Date, in index: DayIndex) -> [TaskDTO] {
        index.all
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
