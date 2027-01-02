import Foundation
import Combine
import WidgetKit

// DayBar 客户端：与 daybar-agent（.NET 进程）通过 Unix domain socket 通信。
//
// 协议：每行一个 JSON。
//   请求  {"id":1,"cmd":"tasks.list","args":{...}}
//   响应  {"id":1,"ok":true,"data":{...}}  /  {"id":1,"ok":false,"error":"..."}
//   事件  {"event":"tasks.changed"}          （无 id）
//
// 设计取舍：业务逻辑全在 C# 端（DayBar.Core），Swift 侧只负责展示与交互，
// 因此这里的命令面很薄，但足以驱动完整界面。

// MARK: - Unix socket 传输层

final class UnixSocket: @unchecked Sendable {
    private var fd: Int32 = -1
    private var buffer = Data()

    var isConnected: Bool { fd >= 0 }

    func connect(path: String) throws {
        close()
        let sock = socket(AF_UNIX, SOCK_STREAM, 0)
        guard sock >= 0 else { throw UnixSocketError.errno("socket") }

        var addr = sockaddr_un()
        addr.sun_family = sa_family_t(AF_UNIX)
        let pathBytes = Array(path.utf8)
        // sockaddr_un.sun_path 是定长 104 字节，超长会被内核拒绝
        guard pathBytes.count < MemoryLayout.size(ofValue: addr.sun_path) else {
            Darwin.close(sock)
            throw UnixSocketError.tooLong(path)
        }
        withUnsafeMutablePointer(to: &addr.sun_path) { ptr in
            ptr.withMemoryRebound(to: CChar.self, capacity: pathBytes.count + 1) { dest in
                for (i, b) in pathBytes.enumerated() { dest[i] = CChar(bitPattern: b) }
                dest[pathBytes.count] = 0
            }
        }

        let len = socklen_t(MemoryLayout<sockaddr_un>.size)
        let rc = withUnsafePointer(to: &addr) { ptr in
            ptr.withMemoryRebound(to: sockaddr.self, capacity: 1) { sap in
                Darwin.connect(sock, sap, len)
            }
        }
        guard rc == 0 else {
            let e = errno
            Darwin.close(sock)
            throw UnixSocketError.errno("connect", e)
        }
        fd = sock
    }

    func send(_ data: Data) throws {
        guard fd >= 0 else { throw UnixSocketError.notConnected }
        var sent = 0
        try data.withUnsafeBytes { (raw: UnsafeRawBufferPointer) in
            while sent < data.count {
                let n = Darwin.send(fd, raw.baseAddress!.advanced(by: sent), data.count - sent, 0)
                if n <= 0 {
                    if errno == EINTR { continue }
                    throw UnixSocketError.errno("send", errno)
                }
                sent += n
            }
        }
    }

    /// 阻塞读取一行（以 \n 结尾）。返回 nil 表示对端关闭。
    func readLine() throws -> Data? {
        guard fd >= 0 else { throw UnixSocketError.notConnected }
        var tmp = [UInt8](repeating: 0, count: 8192)
        while true {
            if let idx = buffer.firstIndex(of: 0x0A) {
                let line = buffer.prefix(idx)
                buffer.removeSubrange(...idx)
                return Data(line)
            }
            let n = recv(fd, &tmp, tmp.count, 0)
            if n == 0 { return nil }
            if n < 0 {
                if errno == EINTR { continue }
                throw UnixSocketError.errno("recv", errno)
            }
            buffer.append(contentsOf: tmp[0..<n])
        }
    }

    func close() {
        if fd >= 0 { Darwin.close(fd); fd = -1 }
    }

    deinit { close() }
}

enum UnixSocketError: LocalizedError {
    case errno(String, Int32 = 0)
    case tooLong(String)
    case notConnected
    case timeout(String)

    var errorDescription: String? {
        switch self {
        case .errno(let op, let e):
            return "\(op) 失败：\(String(cString: strerror(e)))（errno \(e)）"
        case .tooLong(let p):
            return "socket 路径过长：\(p)"
        case .notConnected:
            return "未连接到 agent"
        case .timeout(let cmd):
            return "命令 \(cmd) 超时未响应"
        }
    }
}

// MARK: - 客户端

/// 甘特图时间窗的默认参数。
///
/// 客户端预热与甘特视图首次渲染必须算出**同一个窗口**，否则预热的数据对不上，
/// 视图第一帧就会是空图。所以公式只写这一份，两边都用它。
enum GanttWindow {
    /// 「今天」在时间轴上的默认位置：左侧黄金分割点（0.382）。
    /// 放在最左端等于一进来只能看到过去、看不到未来；黄金分割位两边都留得开。
    static let goldenRatio: Double = 0.382

    /// 默认跨度：双周。
    static let defaultDays = 14

    /// 默认时间窗的首尾自然日零点（epoch 毫秒）。
    static func defaultWindow() -> (from: Int64, to: Int64) {
        let cal = Calendar.current
        let today = cal.startOfDay(for: Date())
        let offset = Int((Double(defaultDays) * goldenRatio).rounded())
        let base = cal.date(byAdding: .day, value: -offset, to: today) ?? today
        let end = cal.date(byAdding: .day, value: defaultDays - 1, to: base) ?? base
        return (DayBarFormat.dayKeyMs(base), DayBarFormat.dayKeyMs(end))
    }
}

@MainActor
final class DayBarClient: ObservableObject {
    @Published private(set) var connected = false
    @Published private(set) var tasks: [TaskDTO] = []
    /// 六个分组的任务（由 agent 计算，见 tasks.grouped）。
    @Published private(set) var groups: [TaskGroupDTO] = []
    /// 「全部任务」页的排序结果（由 agent 计算，见 tasks.sorted）。
    @Published private(set) var sortedTasks: [TaskDTO] = []
    /// 「全部任务」页当前的筛选条件：任务变化时要按同样的条件重新拉排序结果。
    private(set) var sortedFilter = (category: "全部", project: "全部", includeDone: true)
    /// 汇总统计（由 agent 计算，见 tasks.stats）：「已完成」页的列表、菜单栏的待办计数。
    ///
    /// 以前这些统计是几个视图在 **body 里现算**的——每重绘一次就把全部任务
    /// 重扫一遍（复盘页光柱状图就是 7 遍全量遍历）。现在算一次、读现成的。
    @Published private(set) var stats = TaskStatsDTO()
    /// 回顾页的统计（由 agent 按当前时段算好，见 tasks.stats 的 days 参数）。
    ///
    /// 与全量 `stats` 分开：回顾页要按「近 7 天 / 近 30 天 / 全部」切时段，
    /// 而「已完成」页与菜单栏计数要的是全量数据。
    @Published private(set) var reviewStats = TaskStatsDTO()
    /// 回顾页当前的统计时段（天）：0 = 全部时间。
    @Published private(set) var reviewRangeDays = 7
    /// 概览页的三面板任务列表与全年热力图（由 agent 计算，见 tasks.overview）。
    ///
    /// 与 tasks.stats 分开：tasks.stats 仍是「已完成页 / 菜单栏计数」的老口径，
    /// 概览页要的是「已完成 / 逾期 / 待办」三份列表 + 全年每日计数，
    /// 规则在 Core 的 OverviewStats 里。
    @Published private(set) var overview = OverviewDTO()
    /// 概览页当前的统计时段（天）：0 = 全部时间。
    @Published private(set) var overviewRangeDays = 7

    /// 概览页热力图当前显示的年份（0 = 今天所在年）。
    ///
    /// 放在客户端而不是视图里：概览页会整页重建，放视图 @State 会被重置。
    @Published private(set) var overviewYear: Int = 0
    /// 日历数据（由 agent 按天算好，见 tasks.calendar）。键是「本地自然日零点」的 epoch 毫秒。
    @Published private(set) var calendarDays: [Int64: CalendarDayDTO] = [:]
    /// 日历顶部的统计（待办数、逾期数）。
    @Published private(set) var calendarSummary = CalendarSummaryDTO()
    /// 这个月的横条一共用了几条泳道（道号从 0 起）。
    ///
    /// 每格的横条区留一样高，整张月历的横条才落在同一条基线上。
    @Published private(set) var calendarLaneCount = 0
    /// 甘特图数据（由 agent 按时间窗算好，见 tasks.gantt）。
    @Published private(set) var ganttGroups: [GanttGroupDTO] = []
    /// 当前日历数据的月份（yyyy-MM）。
    private var calendarMonth: String = ""
    /// 当前甘特图的时间窗（首尾自然日零点的 epoch 毫秒）；nil = 还没拉过。
    private var ganttWindow: (from: Int64, to: Int64)?
    /// 日历 / 甘特的请求代号：只有最后一次请求的结果会被采用，
    /// 免得拖动时间轴时先发的请求后到、把新窗口的数据覆盖成旧的。
    private var calendarGeneration = 0
    private var ganttGeneration = 0
    @Published private(set) var settings = SettingsDTO()
    @Published private(set) var syncStatus = SyncStatusDTO(state: "disabled")
    @Published private(set) var conflicts: [ConflictDTO] = []
    @Published var lastError: String?
    // 提醒事件不再挂在 client 上：通知由 AppDelegate 统一弹（进程常驻，与窗口无关）。

    private var socket = UnixSocket()
    private var nextId = 1
    private var pending: [Int: CheckedContinuation<JSONValue, Error>] = [:]
    /// 每个在途请求的超时兜底（见 call()）。
    private var pendingTimeouts: [Int: DispatchWorkItem] = [:]
    private var readerThread: Thread?
    private var reconnectTimer: Timer?
    /// 正在重连中：防止定时器触发与上一次重连叠加（见 reconnect()）
    private var reconnecting = false
    /// 已经启动过（工作台窗口可能被 openWindow 再次触发 onAppear）。
    private var started = false
    /// 连不上时的第几次重试——决定这次要等多久（指数退避）。
    private var reconnectAttempt = 0
    /// 刚推给服务端、还没被服务端确认的设置（用于挡住服务端的旧值回灌）。
    private var pendingSettings: SettingsDTO?
    private var pendingSettingsAt: Date?
    /// 在途设置最多保护这么久：超过就以服务端为准（推失败时也能恢复）。
    private static let pendingSettingsTTL: TimeInterval = 5

    /// agent 的 socket 路径（agent 未沙盒化，与主程序共享真实家目录）
    static var socketPath: String {
        // 离屏快照工具（macos/Tools）用 DAYBAR_SOCKET 指到另一个 agent，
        // 这样可以对隔离的数据目录取证，不必动正在跑的那个。
        if let override = ProcessInfo.processInfo.environment["DAYBAR_SOCKET"], !override.isEmpty {
            return override
        }
        let base = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/DayBar")
        return base.appendingPathComponent("agent.sock").path
    }

    // MARK: 生命周期

    /// 重连退避阶梯：1s → 2s → 4s → 8s → 16s → 30s（封顶）。
    ///
    /// 以前是**固定 5 秒**一次重连：agent 要是起不来（比如 launchd 出问题、
    /// 或者用户把它手动杀了），就会 5 秒一次地反复 kickstart —— 既吵又费电，
    /// 还会把 launchd 的 runs 刷爆。指数退避让它越失败越等得久，
    /// 连上就重置回 1 秒。
    static let reconnectBackoff: [TimeInterval] = [1, 2, 4, 8, 16, 30]

    /// 第 attempt 次重连要等多久（秒）。
    ///
    /// 带 ±20% 的随机抖动：同时开了几个 DayBar 时不会一起醒来撞上 agent。
    static func reconnectDelay(attempt: Int,
                               jitter: Double = Double.random(in: -0.2...0.2)) -> TimeInterval {
        let base = attempt < reconnectBackoff.count
            ? reconnectBackoff[attempt]
            : reconnectBackoff[reconnectBackoff.count - 1]
        return max(0.5, base * (1 + jitter))
    }

    func start() {
        // 幂等：工作台窗口可能被 openWindow 再次触发 onAppear，
        // 重复 start 会多挂一个重连定时器。
        guard !started else { return }
        started = true
        Task { await bootstrapAndConnect() }
    }

    /// 只建立 socket 连接，不安装也不拉起 agent。
    ///
    /// 正常启动走 start()（那里还要负责把 LaunchAgent 装上、保证开机自启）。
    /// 离屏预览工具（macos/Tools）只用这个：那种场景下 agent 已经在跑，
    /// 不该去动 LaunchAgent 的注册。
    func connectOnly() {
        connectOnce()
    }

    /// 首次启动：把 LaunchAgent 装好并加载（登录自启靠它），然后连上。
    ///
    /// 注意这里不能因为「agent 已经在跑」就跳过安装：那个 agent 可能是上次运行
    /// 残留的孤儿进程（主程序直接 spawn 的），跳过安装就等于丢了开机自启注册。
    private func bootstrapAndConnect() async {
        await AgentLauncher.bootstrap()
        _ = await AgentLauncher.ensureRunning()
        connectOnce()
        // 没连上就按退避排下一次重连。
        if !connected { scheduleReconnect() }
    }

    /// 排下一次重连（指数退避 + 抖动）。
    private func scheduleReconnect() {
        reconnectTimer?.invalidate()
        let delay = Self.reconnectDelay(attempt: reconnectAttempt)
        reconnectAttempt += 1
        let t = Timer(timeInterval: delay, repeats: false) { [weak self] _ in
            Task { @MainActor in await self?.reconnectTick() }
        }
        // 用 .common：拖动菜单栏弹层时 RunLoop 进的是 tracking 模式，
        // 普通模式下的定时器那段时间不跑 —— 重连就卡住了。
        RunLoop.main.add(t, forMode: .common)
        reconnectTimer = t
    }

    /// 一次重连尝试。成功就重置退避，失败就按新的退避再排一次。
    private func reconnectTick() async {
        guard !connected else {
            reconnectAttempt = 0
            return
        }
        await reconnect()
        if !connected { scheduleReconnect() }
    }

    /// 掉线后的重连：agent 没了就把它拉起来（launchd 的 KeepAlive 也会兜底）。
    ///
    /// ⚠️ 必须防重入：一次重连要 `waitUntilReady` 等最多 10 秒，
    /// 不加锁的话两次重连会叠在一起，各自去 kickstart，把刚启动的 agent 反复杀掉，
    /// 结果 agent 永远起不来（launchd 的 runs 一直涨、socket 一直连不上）。
    private func reconnect() async {
        guard !reconnecting else { return }
        reconnecting = true
        defer { reconnecting = false }

        // 连接还在就别重连：重连会把 socket 换掉，
        // 旧读线程收尾时又会把状态搅乱（见 connectionGeneration）。
        //
        // ⚠️ 这里看的是 `connected` 而不是「socket 的 fd 开没开」：
        // agent 死了以后客户端这头的 fd 还是打开的（内核只关对端），
        // 按 fd 判断会以为「还连着」直接返回 —— 自动重连就永远不发生。
        guard !connected else { return }

        if !AgentLauncher.isRunning() {
            if await AgentLauncher.relaunch() {
                _ = await AgentLauncher.waitUntilReady()
            } else {
                _ = await AgentLauncher.ensureRunning()
            }
        }
        connectOnce()
    }

    /// 小组件快照内容变了 → 让 WidgetKit 重新渲染。
    ///
    /// WidgetKit 只有 .app 进程能调（agent 是 .NET 进程，调不了），
    /// 所以由 agent 广播 `widget.changed`，主程序收到后转成 reloadAllTimelines()。
    private func reloadWidgetTimelines() {
        WidgetCenter.shared.reloadAllTimelines()
    }

    private func connectOnce() {
        do {
            try socket.connect(path: DayBarClient.socketPath)
            connected = true
            // 连上了就重置退避：下次掉线从 1 秒重新开始。
            reconnectAttempt = 0
            startReader()
            Task { await reloadAll() }
        } catch {
            connected = false
            // agent 未启动是常态（首次运行/未开机自启），不当作错误弹给用户
            if lastError == nil { lastError = nil }
        }
    }

    /// 连接「代数」：每次重连 +1。
    ///
    /// 重连时旧的那个读线程还阻塞在老 socket 上，等它醒来会把 connected 改回 false，
    /// 把**新**连接的状态也弄坏——于是每 5 秒重连一次：
    /// 界面一直显示「未连接」，而且每次重连都会重新读一遍设置、重新落一次外观，
    /// 表现就是「窗口隔几秒就闪一下、主题在几个颜色之间来回跳」。
    /// 用代数把旧线程的收尾操作挡掉。
    private var connectionGeneration = 0

    private func startReader() {
        let sock = socket
        connectionGeneration += 1
        let generation = connectionGeneration
        let t = Thread { [weak self] in
            while true {
                do {
                    guard let line = try sock.readLine(), !line.isEmpty else { break }
                    Task { @MainActor in self?.handle(line) }
                } catch {
                    break
                }
            }
            Task { @MainActor in
                // 只有「我还是当前这一代连接」时才能把状态改成断开。
                guard let self, self.connectionGeneration == generation else { return }
                self.connected = false
                // 连接断了：在途请求全部判失败，别让调用方干等到超时。
                self.failPendingCalls()
                // ⚠️ 必须把 socket 关掉：isConnected 只看 fd 开没开，
                // agent 死了以后客户端这头的 fd 还是打开的（内核只是把对端关了），
                // 于是重连逻辑会以为「socket 还连着」直接返回 —— 自动重连从来没生效过。
                // 关掉之后 isConnected 才真的表示「还连着」。
                self.socket.close()
                // 重连定时器不是周期的（改成指数退避了），所以这里要显式排一次。
                self.scheduleReconnect()
            }
        }
        t.name = "daybar.agent.reader"
        t.start()
        readerThread = t
    }

    private func handle(_ line: Data) {
        guard let resp = try? JSONDecoder().decode(IPCResponse.self, from: line) else { return }

        if let event = resp.event {
            Task { await handleEvent(event, payload: resp.data) }
            return
        }
        guard let id = resp.id else { return }
        guard let cont = pending.removeValue(forKey: id) else { return }
        // 响应到了，取消超时兜底。
        pendingTimeouts.removeValue(forKey: id)?.cancel()
        if resp.ok {
            cont.resume(returning: resp.data ?? .null)
        } else {
            cont.resume(throwing: NSError(
                domain: "DayBarAgent", code: -1,
                userInfo: [NSLocalizedDescriptionKey: resp.error ?? "未知错误"]))
        }
    }

    private func handleEvent(_ event: String, payload: JSONValue?) async {
        switch event {
        case "tasks.changed":
            await reloadTasks()
            // 分组与排序是 agent 算的，任务变了要重新拉，
            // 否则菜单栏/全部任务页会显示旧的分界与顺序。
            await reloadGroups()
            await reloadSorted(category: sortedFilter.category,
                              project: sortedFilter.project,
                              includeDone: sortedFilter.includeDone)
            await reloadStats()
            // 日历与甘特同理：任务变了，跨天的区间和甘特条都要重算。
            if !calendarMonth.isEmpty {
                await reloadCalendar(month: calendarMonth, force: true)
            }
            if let w = ganttWindow {
                await reloadGantt(from: w.from, to: w.to, force: true)
            }
        case "settings.changed":
            await reloadSettings()
        case "sync.status":
            await reloadSync()
        case "widget.changed":
            reloadWidgetTimelines()
        case "reminder":
            if let data = payload?.decode(ReminderEvent.self) {
                // 弹通知交给 AppDelegate（进程常驻），不挂在窗口上——
                // 工作台窗口一关，提醒就丢了。
                NotificationCenter.default.post(name: .dayBarReminder, object: data)
            } else if let data = payload?.decode(TaskDTO.self) {
                // 兼容旧版 agent：只推任务本身，没有档位信息。
                NotificationCenter.default.post(name: .dayBarReminder,
                                                object: ReminderEvent(task: data))
            }
        case "conflict":
            await reloadConflicts()
        default:
            break
        }
    }

    // MARK: 调用

    /// 调 agent 的命令。
    ///
    /// - Parameters:
    ///   - cmd: 命令名。
    ///   - args: 参数。
    ///   - timeout: 多久没回就判失败（默认 10 秒）。
    ///     agent 卡死、socket 半死时，不加这个兜底这个 continuation 会永远挂着，
    ///     调用方（比如界面上「正在加载」）就一直转下去。
    func call(_ cmd: String,
              _ args: [String: JSONValue]? = nil,
              timeout: TimeInterval = 10) async throws -> JSONValue {
        guard connected else { throw UnixSocketError.notConnected }
        let id = nextId
        nextId += 1
        let req = IPCRequest(id: id, cmd: cmd, args: args)
        let data = try JSONEncoder().encode(req)
        var line = data
        line.append(0x0A)

        return try await withCheckedThrowingContinuation { cont in
            pending[id] = cont
            // 超时兜底：到点还没回，就自己把这次调用判失败。
            let item = DispatchWorkItem { [weak self] in
                guard let self, let cont = self.pending.removeValue(forKey: id) else { return }
                self.pendingTimeouts.removeValue(forKey: id)
                cont.resume(throwing: UnixSocketError.timeout(cmd))
            }
            pendingTimeouts[id] = item
            DispatchQueue.main.asyncAfter(deadline: .now() + timeout, execute: item)
            do {
                try socket.send(line)
            } catch {
                pendingTimeouts.removeValue(forKey: id)?.cancel()
                pending.removeValue(forKey: id)
                cont.resume(throwing: error)
            }
        }
    }

    /// 连接断了：所有在途请求都要立刻判失败。
    ///
    /// 不处理的话它们会一直挂到超时（10 秒），界面上表现为「点了没反应」。
    private func failPendingCalls() {
        let calls = pending
        pending.removeAll()
        for (_, item) in pendingTimeouts { item.cancel() }
        pendingTimeouts.removeAll()
        for (_, cont) in calls {
            cont.resume(throwing: UnixSocketError.notConnected)
        }
    }

    // MARK: 业务封装

    func reloadAll() async {
        // ⚠️ 顺序要紧：**先拉 meta，再拉任务**。
        // 分类色与优先级文案都按 meta 里的顺序/文案取，
        // 若任务先到、meta 后到，界面会先渲染一帧「分类全是灰、优先级是空字」，
        // 然后突然变成正常颜色——就是那种一闪而过、很难复现的视觉抖动。
        await reloadMeta()
        // agent 正在被换成新版本：后面的请求都会失败，
        // 等重连之后自然会重新拉一遍，这里直接收手（免得界面报错）。
        if agentRestarted { return }
        await reloadTasks()
        await reloadGroups()
        await reloadSorted(category: sortedFilter.category,
                          project: sortedFilter.project,
                          includeDone: sortedFilter.includeDone)
        await reloadStats()
        // 日历预热本月：日历视图自己也会按它要显示的月份再拉一次，
        // 这里只是让首屏打开就有数据，不至于白闪一帧空月历。
        await reloadCalendar(month: DayBarFormat.currentMonthKey())
        // 甘特同理：预热默认时间窗（双周 + 今天在黄金分割位），
        // 甘特视图第一次出现时窗口正好是它，不用等。
        let gantt = GanttWindow.defaultWindow()
        await reloadGantt(from: gantt.from, to: gantt.to)
        await reloadSettings()
        await reloadSync()
    }

    /// 拉取全局元数据（分类、优先级文案、本周边界）。
    ///
    /// 这些常量只在 agent 里有一份实现（Core 的 DayBarMeta），
    /// Swift 侧不再自己写一份分类表或 priorityName。
    func reloadMeta() async {
        do {
            let v = try await call("meta.get")
            if let m = v.decode(MetaDTO.self) {
                DayBarMeta.shared.update(from: m)
                await ensureAgentIsCurrent(startedAt: m.startedAt)
            }
        } catch { lastError = error.localizedDescription }
    }

    /// 装了新版本但后台跑的还是旧 agent → 把它换掉。
    ///
    /// 只在一次 App 运行里判定一次（`checkedAgentBuild`）：
    /// 否则每次重连都会重新判一次，反复重启 agent。
    /// 换掉之后 socket 会断，读线程置 `connected=false`，
    /// 走既有的重连流程重新连上新 agent——不用另写一套重连。
    private func ensureAgentIsCurrent(startedAt: Int64?) async {
        guard !checkedAgentBuild else { return }
        checkedAgentBuild = true
        guard AgentBuild.isStale(agentStartedAt: startedAt) else { return }
        agentRestarted = true
        await AgentLauncher.restartAgent()
    }

    /// 本次 App 运行是否已经判过 agent 版本。
    private var checkedAgentBuild = false
    /// 本次 App 运行是否正在把 agent 换成新版本（换完等重连再拉数据）。
    private var agentRestarted = false

    /// 拉取分组的任务。
    ///
    /// 分组规则在 Core 的 TaskQuery.Grouped 里，与小组件快照、Windows 常驻条同一份实现。
    /// Swift 侧原来自己分一遍（MenuTaskList），两边的分组边界迟早会不一致。
    ///
    /// - Parameters:
    ///   - doneLimit: 「已完成」组最多取几条；0 = 不限。
    ///   - includeDone: 是否包含「已完成」组。菜单栏待办列表不要它（默认 false）；
    ///                   含「已完成」的完整分组由小组件快照走另一条路产出。
    func reloadGroups(doneLimit: Int = 20, includeDone: Bool = false) async {
        do {
            let v = try await call("tasks.grouped", [
                "doneLimit": .of(doneLimit),
                "includeDone": .of(includeDone),
            ])
            if let g = v.decode(TaskGroupsDTO.self) {
                groups = g.groups
            }
        } catch { lastError = error.localizedDescription }
    }

    /// 拉取「全部任务」页的扁平列表（按分类/项目筛选 + 可选含已完成 + 固定排序）。
    ///
    /// 排序规则在 Core 的 TaskQuery.Sorted 里，Swift 侧原来自己排一遍。
    /// 分类与项目是**二选一**：选中一边时 UI 会把另一边清掉。
    func reloadSorted(category: String, project: String, includeDone: Bool) async {
        sortedFilter = (category, project, includeDone)
        do {
            let v = try await call("tasks.sorted", [
                "category": .of(category),
                "project": .of(project),
                "includeDone": .of(includeDone),
            ])
            if let l = v.decode(TaskListDTO.self) {
                sortedTasks = l.tasks
            }
        } catch { lastError = error.localizedDescription }
    }

    /// 拉取汇总统计（已完成页 / 菜单栏计数）+ 回顾页的时段统计。
    ///
    /// 规则在 Core 的 TaskStats 里。以前这段散在 Swift 的 OverviewView /
    /// WorkbenchView / MenuTaskList 里，而且都写在 body 里，每次重绘都重算一遍。
    func reloadStats() async {
        do {
            let v = try await call("tasks.stats")
            if let s = v.decode(TaskStatsDTO.self) {
                stats = s
            }
        } catch { lastError = error.localizedDescription }
        await reloadReviewStats(days: reviewRangeDays)
        await reloadOverview(days: overviewRangeDays)
    }

    /// 拉取回顾页的时段统计。
    ///
    /// - Parameter days: 统计时段（天）。0 = 全部时间。
    func reloadReviewStats(days: Int) async {
        reviewRangeDays = days
        do {
            let v = try await call("tasks.stats", ["days": .of(days)])
            if let s = v.decode(TaskStatsDTO.self) {
                reviewStats = s
            }
        } catch { lastError = error.localizedDescription }
    }

    /// 拉取概览页的三面板任务列表与全年热力图。
    ///
    /// 规则在 Core 的 OverviewStats 里，与 Windows 端概览页同一份实现。
    ///
    /// - Parameters:
    ///   - days: 统计时段（天）。0 = 全部时间。
    ///   - year: 热力图的自然年。0 = 今天所在年；nil = 沿用当前选中的年份。
    func reloadOverview(days: Int, year: Int? = nil) async {
        overviewRangeDays = days
        let y = year ?? overviewYear
        overviewYear = y
        do {
            let v = try await call("tasks.overview", ["days": .of(days), "year": .of(y)])
            if let o = v.decode(OverviewDTO.self) {
                overview = o
            }
        } catch { lastError = error.localizedDescription }
    }

    /// 切换概览页热力图的年份（0 = 回到今年）。
    ///
    /// 只影响热力图：三面板与 KPI 仍按统计时段算，不会因为切年份而变。
    func reloadOverviewYear(_ year: Int) async {
        await reloadOverview(days: overviewRangeDays, year: year)
    }

    /// 切换概览页的统计时段（天）。0 = 全部时间。
    ///
    /// 柱状图 / 分类 / 项目统计走 tasks.stats，三面板与全年热力图走 tasks.overview，
    /// 两边**必须**用同一个时段——否则 KPI 数字与面板条数对不上。
    func reloadOverviewRange(days: Int) async {
        await reloadReviewStats(days: days)
        await reloadOverview(days: days)
    }

    /// 拉取日历数据（按天算好）。
    ///
    /// 规则在 Core 的 CalendarQuery 里。以前这段在 CalendarView 的 body 里，
    /// 每渲染一次就把全部任务重扫一遍——点一下日期要等它算完才动。
    /// 现在客户端按天查表，body 里不再有任何 O(任务数) 的计算。
    ///
    /// - Parameters:
    ///   - month: "yyyy-MM"。同一个月份重复调用不会重新发请求。
    ///   - force: 强制重拉（任务数据变了时用）。
    func reloadCalendar(month: String, force: Bool = false) async {
        if !force && month == calendarMonth { return }
        calendarMonth = month
        calendarGeneration += 1
        let generation = calendarGeneration
        do {
            let v = try await call("tasks.calendar", ["month": .of(month)])
            // 有更新的请求在飞，这次的结果直接丢掉。
            guard generation == calendarGeneration else { return }
            if let c = v.decode(CalendarDTO.self) {
                var map: [Int64: CalendarDayDTO] = [:]
                map.reserveCapacity(c.days.count)
                for d in c.days { map[d.dayKey] = d }
                calendarDays = map
                calendarSummary = c.summary
                calendarLaneCount = c.laneCount
            }
        } catch {
            lastError = error.localizedDescription
            // 拉失败就别记着这个月份，否则下次同样的月份会被「已经拉过了」挡掉。
            if generation == calendarGeneration { calendarMonth = "" }
        }
    }

    /// 拉取甘特图数据（时间窗里可见的任务条，按分类分好组）。
    ///
    /// 规则在 Core 的 GanttQuery 里，客户端只做像素排布。
    ///
    /// - Parameters:
    ///   - from / to: 时间窗首尾的本地自然日零点（epoch 毫秒）。
    ///   - force: 强制重拉（任务数据变了时用）。
    func reloadGantt(from: Int64, to: Int64, force: Bool = false) async {
        if !force, let w = ganttWindow, w.from == from, w.to == to { return }
        ganttWindow = (from, to)
        ganttGeneration += 1
        let generation = ganttGeneration
        do {
            let v = try await call("tasks.gantt", [
                "from": .of(from),
                "to": .of(to),
            ])
            // 拖动时间轴时会连发好几个请求，只认最后一次的。
            guard generation == ganttGeneration else { return }
            if let g = v.decode(GanttDTO.self) {
                ganttGroups = g.groups
            }
        } catch {
            lastError = error.localizedDescription
            // 拉失败就别记着这个窗口，否则下次同样的窗口会被「已经拉过了」挡掉。
            if generation == ganttGeneration { ganttWindow = nil }
        }
    }

    func reloadTasks() async {
        do {
            let v = try await call("tasks.list")
            tasks = v.decode([TaskDTO].self) ?? []
        } catch {
            lastError = error.localizedDescription
        }
    }

    func reloadSettings() async {
        do {
            let v = try await call("settings.get")
            if let s = v.decode(SettingsDTO.self) {
                // 服务端还没追上我们刚推上去的值 → 保留本地那份，别回灌。
                // 否则界面会在「本地新值 / 服务端旧值」之间反复横跳，
                // 表现就是「点一下主题，窗口闪个不停、颜色来回跳」。
                if let pending = pendingSettings {
                    let age = Date().timeIntervalSince(pendingSettingsAt ?? .distantPast)
                    if age < Self.pendingSettingsTTL, pending != s {
                        return
                    }
                }
                pendingSettings = nil
                settings = s
                // 外观设置要落到运行时（字体缩放 / 配色方案 / 深浅色），否则存了也不生效
                ThemeRuntime.apply(s)
            }
        } catch { lastError = error.localizedDescription }
    }

    func reloadSync() async {
        do {
            let v = try await call("sync.status")
            if let s = v.decode(SyncStatusDTO.self) { syncStatus = s }
        } catch { lastError = error.localizedDescription }
    }

    func reloadConflicts() async {
        do {
            let v = try await call("conflicts.list")
            conflicts = v.decode([ConflictDTO].self) ?? []
        } catch { lastError = error.localizedDescription }
    }

    func addTask(_ t: TaskDTO) async {
        await mutate("tasks.add", ["task": .of(t)])
    }

    func updateTask(_ t: TaskDTO) async {
        await mutate("tasks.update", ["task": .of(t)])
    }

    func toggleDone(_ t: TaskDTO) async {
        await mutate("tasks.toggleDone", ["id": .number(Double(t.id))])
    }

    func removeTask(_ t: TaskDTO) async {
        await mutate("tasks.remove", ["id": .number(Double(t.id))])
    }

    func toggleSubtask(taskId: Int64, subtaskId: Int64) async {
        await mutate("tasks.toggleSubtask", [
            "taskId": .number(Double(taskId)),
            "subtaskId": .number(Double(subtaskId)),
        ])
    }

    func saveSettings(_ s: SettingsDTO) async {
        // 记住「在途」的值：服务端回灌时如果还没追上就忽略（见 reloadSettings）。
        pendingSettings = s
        pendingSettingsAt = Date()
        // 外观立刻生效，不等服务端往返——这是「点主题没反应」的关键。
        ThemeRuntime.apply(s)
        await mutate("settings.save", ["settings": .of(s)])
    }

    func quickParse(_ text: String) async -> QuickParseDTO? {
        guard let v = try? await call("quickParse", ["text": .string(text)]) else { return nil }
        return v.decode(QuickParseDTO.self)
    }

    func forceSync() async {
        await mutate("sync.now")
    }

    func logout() async {
        await mutate("sync.logout")
    }

    func login(serverUrl: String, email: String, password: String, inviteCode: String?) async throws {
        // 同步地址只允许 https（见 ServerAddress）。
        // 界面层已经拦过一次，这里再挡一道：以后要是多一条调用路径，
        // 也不至于把明文地址递到 agent 手上。
        let address = ServerAddress.validate(serverUrl)
        if let error = address.error {
            throw DayBarError.invalidServerAddress(error)
        }
        var args: [String: JSONValue] = [
            "serverUrl": .string(address.url),
            "email": .string(email),
            "password": .string(password),
        ]
        if let inviteCode, !inviteCode.isEmpty { args["inviteCode"] = .string(inviteCode) }
        _ = try await call("sync.login", args)
    }

    func exportICS() async -> String? {
        guard let v = try? await call("export.ics") else { return nil }
        return v.stringValue
    }

    func backup() async -> String? {
        guard let v = try? await call("backup") else { return nil }
        return v.stringValue
    }

    /// 数据目录路径（由 agent 给出）。
    ///
    /// ⚠️ 只返回路径，**不开目录**：打开访达是 AppKit 的事，而本文件被主程序与
    /// 小组件两边编译（小组件里不该拉 AppKit）。由调用方（设置页）去打开。
    ///
    /// 路径必须问 agent，不能在客户端写死 `~/Library/Application Support/DayBar`：
    /// agent 支持 `--data-dir` 覆盖（测试、多实例），写死就会打开一个不相干的目录。
    func dataDirPath() async -> String? {
        guard let v = try? await call("dataDir") else { return nil }
        return v.stringValue
    }

    private func mutate(_ cmd: String, _ args: [String: JSONValue]? = nil) async {
        do {
            _ = try await call(cmd, args)
        } catch {
            lastError = error.localizedDescription
        }
    }
}
