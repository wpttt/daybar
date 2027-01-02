import SwiftUI

// DayBar 月历视图 —— 与 Windows 端 MonthCalendar 功能对等。
//
// 列序按 Calendar.current.firstWeekday 排布（系统默认周日起，可在「系统设置 › 通用 › 语言与地区」里改）。
// 跨天任务在它经历的每一天都画一段横条，只有真正的首日/末日那一段做圆角，视觉上是一根连着的条；
// 单日任务和「只有开始没有截止」的任务收成分类色圆点（最多 4 个，其余折成 +N）。
//
// 每格的结构固定为「日期号 → 横条区 → 圆点行」，横条区高度也是固定的：
// 横条排在点上面，点再多也顶不动它，跨天的条才能逐格连成一条直线。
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
    private static let headerRowHeight: CGFloat = 20

    // ── 月格内部的几何 ──
    //
    // 全部固定：格子里的内容高度必须一致，否则横条会被别的东西顶开。
    // 一根横条的高度。
    private static let barHeight: CGFloat = 14
    /// 横条区最多留几道。一个月里同时有三四条互相重叠的跨天任务才会用满；
    /// 定个上限是怕极端情况下把格子撑爆（行高是固定的）。
    private static let maxBarLanes = 3
    /// 没有泳道信息时（老版本 agent）紧凑排，最多放几根。
    private static let fallbackSlotCount = 2
    /// 「+N」那一行的高度（没有溢出时也留着）。
    private static let overflowRowHeight: CGFloat = 12
    /// 圆点行的高度。
    private static let dotsRowHeight: CGFloat = 8

    /// 横条区留几道：agent 算出来的泳道数（整个月统一），再受高度限制。
    private static func barLaneCount(for laneCount: Int, cap: Int) -> Int {
        min(min(max(0, laneCount), maxBarLanes), max(0, cap))
    }

    /// 横条区的总高度（固定）：几道条 + 间隔 + 一行「+N」。
    private static func barBandHeight(laneCount: Int) -> CGFloat {
        guard laneCount > 0 else { return 0 }
        return CGFloat(laneCount) * barHeight
            + CGFloat(laneCount - 1) * 3
            + 3
            + overflowRowHeight
    }

    /// 当前可用高度下，月格最多还能画几道横条。
    ///
    /// 窗口较矮时如果仍按 3 道排，6 行格子的最小内容高度会超过窗口，
    /// 把整页顶出屏幕（内容顶到标题栏下面、和「DayBar」重叠）。
    /// 这里按每行实际能分到的高度倒推还能放几道，放不下的条收进「+N」。
    private static func laneCap(forAvailableHeight height: CGFloat) -> Int {
        let fontScale = max(1, Palette.fontScale)
        let headerHeight = 19 * fontScale + 10          // 月份导航行（16pt 文字 + 下边距 10）
        let gridHeight = height
            - PageMetrics.inset * 2                     // 页面上下留白
            - headerHeight
            - headerRowHeight                           // 星期头
        let rowHeight = (max(0, gridHeight) - 5) / 6    // 6 行之间的 5 条 1pt 间隔
        // 每格固定占位：日期号（含上下 padding）+ 圆点行 + 两个 3pt 间隔 + 格子上下内边距。
        let fixed = (13 * fontScale + 4) + dotsRowHeight + 6 + 8
        for lanes in stride(from: maxBarLanes, through: 0, by: -1) {
            if fixed + barBandHeight(laneCount: lanes) <= rowHeight {
                return lanes
            }
        }
        return 0
    }

    // MARK: - 主体

    var body: some View {
        GeometryReader { geo in
            // GeometryReader 拿到的高度**已经**扣掉了顶栏安全区（实测窗口 692 高时
            // 这里给 640 = 692 − 52，760 高时给 708），直接当可用高度用：
            // 格子填满它，横条道数按它收缩。若再减一次 safeAreaInsets.top 会多出 52pt 底部空白。
            // 万一内容仍超过窗口（比如字号很大），ScrollView 负责滚动，
            // WorkbenchChrome 的滚动监听随后会把顶栏渐变显示出来，不会重叠。
            let available = max(0, geo.size.height)
            let laneCap = Self.laneCap(forAvailableHeight: available)
            ScrollView {
                VStack(spacing: 0) {
                    header
                    HStack(alignment: .top, spacing: 12) {
                        // 星期头必须和格子在同一个 HStack 里，宽度才会一致。
                        // 放在外面的话它会横跨整个内容区（含右侧面板），必然对不齐。
                        VStack(spacing: 0) {
                            weekdayHeader
                            monthGrid(laneCap: laneCap)
                        }
                        VStack(spacing: 0) {
                            // 日期标题单独一行：与星期头同一水平线
                            panelTitle
                            // 卡片：顶边与月格顶边对齐
                            dayPanel
                        }
                        .frame(width: panelWidth)
                    }
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                }
                .padding(PageMetrics.inset)
                .frame(minHeight: available, alignment: .top)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(Palette.bg)
        .onAppear { syncAnchor() }
        .onChange(of: selectedDate) { _, _ in syncAnchor() }
        // 日历数据由 agent 按天算好（tasks.calendar），这里按显示的月份去要。
        // 换月时才重新拉一次，body 里不再有 O(任务数) 的重算。
        .task(id: monthKey) { await client.reloadCalendar(month: monthKey) }
    }

    // MARK: - 顶部导航

    private var header: some View {
        HStack(spacing: 8) {
            navButton("chevron.left", help: "上个月") { shiftMonth(-1) }

            Text(CalFmt.month.string(from: monthStart))
                .font(Palette.font(16, weight: .semibold))
                .foregroundStyle(Palette.title)
                .frame(minWidth: 110, alignment: .leading)

            navButton("chevron.right", help: "下个月") { shiftMonth(1) }

            Button("今天") { jumpToToday() }
                .buttonStyle(TodayButtonStyle())
                .padding(.leading, 2)

            Spacer(minLength: 12)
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
        .frame(height: Self.headerRowHeight)
    }

    /// 右侧面板的标题行：与星期头同一水平线。
    private var panelTitle: some View {
        HStack(spacing: 6) {
            Text(CalFmt.day.string(from: selectedDay))
                .font(Palette.font(13, weight: .semibold))
                .foregroundStyle(Palette.title)
                .lineLimit(1)
            Spacer(minLength: 0)
        }
        .frame(height: Self.headerRowHeight)
    }

    // MARK: - 月网格

    private func monthGrid(laneCap: Int) -> some View {
        VStack(spacing: 1) {
            ForEach(0..<6, id: \.self) { row in
                HStack(spacing: 1) {
                    ForEach(0..<7, id: \.self) { col in
                        dayCell(gridDays[row * 7 + col], row: row, col: col, laneCap: laneCap)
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

    private func dayCell(_ day: Date, row: Int, col: Int, laneCap: Int) -> some View {
        let inMonth = cal.isDate(day, equalTo: monthStart, toGranularity: .month)
        let isToday = cal.isDateInToday(day)
        let isSelected = cal.isDate(day, inSameDayAs: selectedDate)
        // 当天的数据由 agent 算好（tasks.calendar），这里只查表。
        let entry = inMonth ? dayEntry(day) : nil
        let barsHere = entry?.bars ?? []
        // 圆点 = 单日任务；跨天任务画横条，不画圆点。
        let dotsHere = (entry?.items ?? []).filter { !$0.isMultiDay }.map(\.task)

        return VStack(alignment: .leading, spacing: 3) {
            dayNumber(day, isToday: isToday, inMonth: inMonth)

            // 条在上、点在下。
            //
            // 以前是点在上、条在下：点行的高度取决于当天有几个点，
            // 于是条的位置也跟着上下浮动——跨天的任务条在格与格之间错位，
            // 看起来就是「一条任务被拆成了好几段」。
            // 把条挪到点上面，条的位置就只跟日期号那一行有关了。
            barBand(barsHere, day: day, laneCap: laneCap)

            // 点行固定高度：整张月历的圆点落在同一条线上。
            dotsRow(dotsHere)

            Spacer(minLength: 0)
        }
        .padding(.horizontal, 5)
        .padding(.vertical, 4)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .background(cellBackground(inMonth: inMonth, isToday: isToday))
        .overlay(
            selectionShape(row: row, col: col)
                .stroke(isSelected ? Palette.scheme : Color.clear, lineWidth: 1.5)
                .padding(Self.selectionInset)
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
                    .fill(isToday ? Palette.scheme : Color.clear)
            )
    }

    private func cellBackground(inMonth: Bool, isToday: Bool) -> Color {
        if isToday { return Palette.scheme.opacity(0.06) }
        return inMonth ? Palette.card : Palette.grayLight.opacity(0.45)
    }

    // ── 选中框 ──
    //
    // 月格整块是圆角矩形（10，见 monthGrid）并被 clipShape 裁切，格子本身却是直角：
    // 选中框画在格子边界上时，落在四个角上的那一格会被切掉一个角，
    // 与月格边缘重合的那条边还会被月格自己的 1pt 边框压住一半，看起来变细。
    // 所以选中框**内缩 2pt**（外沿落在月格边框之内），
    // 四个角上的格子再按同心圆角（10 − 2 = 8）收圆——圆心与月格圆角重合，不会被裁。
    private static let selectionInset: CGFloat = 2
    private static let gridCornerRadius: CGFloat = 10

    private func selectionShape(row: Int, col: Int) -> UnevenRoundedRectangle {
        let r = Self.gridCornerRadius - Self.selectionInset
        return UnevenRoundedRectangle(
            topLeadingRadius: (row == 0 && col == 0) ? r : 0,
            bottomLeadingRadius: (row == 5 && col == 0) ? r : 0,
            bottomTrailingRadius: (row == 5 && col == 6) ? r : 0,
            topTrailingRadius: (row == 0 && col == 6) ? r : 0,
            style: .continuous
        )
    }

    /// 圆点行：单日任务。
    ///
    /// 固定高度——这一行永远落在横条区下面同一个位置，
    /// 整张月历的圆点才对齐成一条线。
    private func dotsRow(_ tasks: [TaskDTO]) -> some View {
        HStack(spacing: 3) {
            ForEach(tasks.prefix(4)) { t in
                CategoryDot(category: t.category, size: 6)
                    .help(TaskTip.text(t))
            }
            if tasks.count > 4 {
                Text("+\(tasks.count - 4)")
                    .font(Palette.font(8.5, weight: .medium))
                    .foregroundStyle(Palette.text3)
            }
            Spacer(minLength: 0)
        }
        .frame(height: Self.dotsRowHeight)
    }

    /// 横条区：跨天任务。
    ///
    /// 高度是**固定**的（几道泳道 + 一行「+N」），跟当天有几根条、有几个点都无关。
    /// 这是跨天条能连成一条的关键：格子里的内容高度只要一致，
    /// 横条就不会被别的东西顶开，逐格拼起来才是直的。
    ///
    /// 条按**泳道号**占位。同一条跨天任务在它经过的每一天都拿到同一个道号
    /// （agent 那边算好，见 Core 的 CalendarQuery 的泳道分配），
    /// 所以逐格拼起来是连续的一条。某天没有更靠前的道，那一道就空着——
    /// 空着比跳行好看着。
    private func barBand(_ bars: [CalendarBarDTO], day: Date, laneCap: Int) -> some View {
        let monthLanes = Self.barLaneCount(for: client.calendarLaneCount, cap: laneCap)
        var slots: [Int: CalendarBarDTO] = [:]
        var overflow = 0
        // 这一格要画几道：整个月统一（这样每格一样高）。
        var bandLanes = monthLanes

        if monthLanes > 0 {
            for bar in bars {
                if bar.lane < monthLanes {
                    slots[bar.lane] = bar
                } else {
                    overflow += 1
                }
            }
        } else if !bars.isEmpty {
            if laneCap <= 0 {
                // 高度连一道横条都放不下：全部收成「+N」，别把格子撑高。
                overflow = bars.count
            } else {
                // 没有泳道信息（老版本 agent）：退回按顺序紧凑排，最多两根。
                bandLanes = min(Self.fallbackSlotCount, laneCap)
                for (i, bar) in bars.prefix(bandLanes).enumerated() {
                    slots[i] = bar
                }
                overflow = bars.count - bandLanes
            }
        }

        let height = bandLanes > 0
            ? Self.barBandHeight(laneCount: bandLanes)
            : (overflow > 0 ? Self.overflowRowHeight : 0)
        return VStack(alignment: .leading, spacing: 3) {
            ForEach(0..<bandLanes, id: \.self) { lane in
                if let bar = slots[lane] {
                    barStrip(bar, day: day)
                } else {
                    Color.clear.frame(height: Self.barHeight)
                }
            }
            if overflow > 0 {
                Text("+\(overflow)")
                    .font(Palette.font(9, weight: .medium))
                    .foregroundStyle(Palette.text3)
                    .padding(.leading, 4)
                    .frame(height: Self.overflowRowHeight, alignment: .leading)
            } else if bandLanes > 0 {
                Color.clear.frame(height: Self.overflowRowHeight)
            }
        }
        .frame(height: height, alignment: .top)
    }

    /// 一格里的那段任务条：整条任务在首日/末日才做圆角，中间段是直角矩形，跨格拼起来就是一条。
    private func barStrip(_ bar: CalendarBarDTO, day: Date) -> some View {
        let dayMs = DayBarFormat.dayKeyMs(day)
        let startsHere = bar.from == dayMs
        let endsHere = bar.to == dayMs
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
            .fill(Palette.category(bar.task.category).opacity(bar.task.isDone ? 0.38 : 0.95))
            .frame(maxWidth: .infinity)
            .frame(height: Self.barHeight)
            .overlay(alignment: .leading) {
                if showsTitle {
                    Text(bar.task.title)
                        .font(Palette.font(9.5, weight: .medium))
                        .foregroundStyle(Color.white)
                        .lineLimit(1)
                        .padding(.horizontal, 4)
                }
            }
            .clipShape(shape)
            .help(TaskTip.text(bar.task))
            .highPriorityGesture(TapGesture().onEnded { onEditTask(bar.task) })
            // 任务条上双击也走编辑：否则会穿透到外层的「双击空白格新建」
            .highPriorityGesture(TapGesture(count: 2).onEnded { onEditTask(bar.task) })
    }

    // MARK: - 选中日面板

    private var dayPanel: some View {
        let items = (dayEntry(selectedDay)?.items ?? []).map(\.task)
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
        LazyVStack(alignment: .leading, spacing: 5) {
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
        .help(TaskTip.text(t))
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

    /// 当前展示的月份（yyyy-MM）：向 agent 要日历数据时用它定位。
    private var monthKey: String {
        DayBarFormat.monthKey.string(from: monthStart)
    }

    /// 某一天的数据（agent 按天算好的，见 tasks.calendar）。
    private func dayEntry(_ day: Date) -> CalendarDayDTO? {
        client.calendarDays[DayBarFormat.dayKeyMs(day)]
    }

    /// 区间文案：同一天只写一个日期，跨天写「起 – 止」。
    private func rangeText(from: Int64, to: Int64) -> String {
        let f = CalFmt.short
        if from == to {
            return f.string(from: DayBarFormat.date(ms: from))
        }
        return "\(f.string(from: DayBarFormat.date(ms: from))) – \(f.string(from: DayBarFormat.date(ms: to)))"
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
// 日期格式统一走 DayBarFormat（唯一一处）。
private enum CalFmt {
    static var month: DateFormatter { DayBarFormat.month }
    static var day: DateFormatter { DayBarFormat.day }
    static var short: DateFormatter { DayBarFormat.shortSlash }
}
