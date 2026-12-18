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

    var errorDescription: String? {
        switch self {
        case .errno(let op, let e):
            return "\(op) 失败：\(String(cString: strerror(e)))（errno \(e)）"
        case .tooLong(let p):
            return "socket 路径过长：\(p)"
        case .notConnected:
            return "未连接到 agent"
        }
    }
}

// MARK: - 客户端

@MainActor
final class DayBarClient: ObservableObject {
    @Published private(set) var connected = false
    @Published private(set) var tasks: [TaskDTO] = []
    /// 六个分组的任务（由 agent 计算，见 tasks.grouped）。
    @Published private(set) var groups: [TaskGroupDTO] = []
    /// 「全部任务」页的排序结果（由 agent 计算，见 tasks.sorted）。
    @Published private(set) var sortedTasks: [TaskDTO] = []
    /// 「全部任务」页当前的筛选条件：任务变化时要按同样的条件重新拉排序结果。
    private(set) var sortedFilter = (category: "全部", includeDone: true)
    @Published private(set) var settings = SettingsDTO()
    @Published private(set) var syncStatus = SyncStatusDTO(state: "disabled")
    @Published private(set) var conflicts: [ConflictDTO] = []
    @Published var lastError: String?
    // 提醒事件不再挂在 client 上：通知由 AppDelegate 统一弹（进程常驻，与窗口无关）。

    private var socket = UnixSocket()
    private var nextId = 1
    private var pending: [Int: CheckedContinuation<JSONValue, Error>] = [:]
    private var readerThread: Thread?
    private var reconnectTimer: Timer?
    /// 正在重连中：防止定时器触发与上一次重连叠加（见 reconnect()）
    private var reconnecting = false
    /// 刚推给服务端、还没被服务端确认的设置（用于挡住服务端的旧值回灌）。
    private var pendingSettings: SettingsDTO?
    private var pendingSettingsAt: Date?
    /// 在途设置最多保护这么久：超过就以服务端为准（推失败时也能恢复）。
    private static let pendingSettingsTTL: TimeInterval = 5

    /// agent 的 socket 路径（agent 未沙盒化，与主程序共享真实家目录）
    static var socketPath: String {
        let base = FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/DayBar")
        return base.appendingPathComponent("agent.sock").path
    }

    // MARK: 生命周期

    func start() {
        // 幂等：工作台窗口可能被 openWindow 再次触发 onAppear，
        // 重复 start 会多挂一个重连定时器。
        guard reconnectTimer == nil else { return }
        reconnectTimer = Timer.scheduledTimer(withTimeInterval: 5, repeats: true) { [weak self] _ in
            Task { @MainActor in
                guard let self, !self.connected else { return }
                await self.reconnect()
            }
        }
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
    }

    /// 掉线后的重连：agent 没了就把它拉起来（launchd 的 KeepAlive 也会兜底）。
    ///
    /// ⚠️ 必须防重入：定时器每 5 秒触发一次，而一次重连要 `waitUntilReady` 等最多 10 秒。
    /// 不加锁的话两次重连会叠在一起，各自去 kickstart，把刚启动的 agent 反复杀掉，
    /// 结果 agent 永远起不来（launchd 的 runs 一直涨、socket 一直连不上）。
    private func reconnect() async {
        guard !reconnecting else { return }
        reconnecting = true
        defer { reconnecting = false }

        // socket 还连着就别重连：重连会把 socket 换掉，
        // 旧读线程收尾时又会把状态搅乱（见 connectionGeneration）。
        guard !socket.isConnected else {
            connected = true
            return
        }

        if !AgentLauncher.isRunning() {
            if AgentLauncher.relaunch() {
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
            await reloadSorted(category: sortedFilter.category, includeDone: sortedFilter.includeDone)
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

    func call(_ cmd: String, _ args: [String: JSONValue]? = nil) async throws -> JSONValue {
        guard connected else { throw UnixSocketError.notConnected }
        let id = nextId
        nextId += 1
        let req = IPCRequest(id: id, cmd: cmd, args: args)
        let data = try JSONEncoder().encode(req)
        var line = data
        line.append(0x0A)

        return try await withCheckedThrowingContinuation { cont in
            pending[id] = cont
            do {
                try socket.send(line)
            } catch {
                pending.removeValue(forKey: id)
                cont.resume(throwing: error)
            }
        }
    }

    // MARK: 业务封装

    func reloadAll() async {
        // ⚠️ 顺序要紧：**先拉 meta，再拉任务**。
        // 分类色与优先级文案都按 meta 里的顺序/文案取，
        // 若任务先到、meta 后到，界面会先渲染一帧「分类全是灰、优先级是空字」，
        // 然后突然变成正常颜色——就是那种一闪而过、很难复现的视觉抖动。
        await reloadMeta()
        await reloadTasks()
        await reloadGroups()
        await reloadSorted(category: sortedFilter.category, includeDone: sortedFilter.includeDone)
        await reloadSettings()
        await reloadSync()
    }

    /// 拉取全局元数据（分类、优先级文案、本周边界）。
    ///
    /// 这些常量只在 agent 里有一份实现（Core 的 DayBarMeta），
    /// Swift 侧不再自己写一份分类表和 priorityName。
    func reloadMeta() async {
        do {
            let v = try await call("meta.get")
            if let m = v.decode(MetaDTO.self) {
                DayBarMeta.shared.update(from: m)
            }
        } catch { lastError = error.localizedDescription }
    }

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

    /// 拉取「全部任务」页的扁平列表（按分类筛选 + 可选含已完成 + 固定排序）。
    ///
    /// 排序规则在 Core 的 TaskQuery.Sorted 里，Swift 侧原来自己排一遍。
    func reloadSorted(category: String, includeDone: Bool) async {
        sortedFilter = (category, includeDone)
        do {
            let v = try await call("tasks.sorted", [
                "category": .of(category),
                "includeDone": .of(includeDone),
            ])
            if let l = v.decode(TaskListDTO.self) {
                sortedTasks = l.tasks
            }
        } catch { lastError = error.localizedDescription }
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
                // 外观设置要落到运行时（字体缩放 / 字体颜色 / 深浅色），否则存了也不生效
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
        var args: [String: JSONValue] = [
            "serverUrl": .string(serverUrl),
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

    func openDataDir() async {
        _ = try? await call("dataDir")
    }

    private func mutate(_ cmd: String, _ args: [String: JSONValue]? = nil) async {
        do {
            _ = try await call(cmd, args)
        } catch {
            lastError = error.localizedDescription
        }
    }
}
