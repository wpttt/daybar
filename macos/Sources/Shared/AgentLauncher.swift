import Foundation

// 把 daybar-agent 拉起来，并保证它在跑。
//
// 首选 macOS 原生的 LaunchAgent：
//   · RunAtLoad → 登录自启，满足「开机自启」需求；
//   · 进程独立于主程序存活 → 关掉工作台窗口不会停同步；
//   · KeepAlive → agent 崩了 launchd 自动重启。
// 装不上（.app 被移动过、plist 失效）时退回直接 spawn bundle 内的 agent。
//
// 注意：agent 自己有单实例锁（DataDir/agent.lock），
// 所以「LaunchAgent 已经在跑」和「主程序再 spawn 一个」不会撞车——
// 后者会看到锁被占用，直接安静退出。
//
// ⚠️ 所有 launchctl 调用都在**后台队列**上跑，绝不在 MainActor 上跑：
// launchctl 偶尔要几百毫秒（要走 launchd 的 IPC），在主线程上跑等于把整个
// 界面冻住——启动时最明显，表现为「点哪儿都没反应，窗口一片白」。

enum AgentLauncher {

    static let label = "top.daybar.app.agent"

    static var home: URL { FileManager.default.homeDirectoryForCurrentUser }

    /// agent 的 Unix domain socket
    static var socketPath: String {
        home.appendingPathComponent("Library/Application Support/DayBar/agent.sock").path
    }

    /// bundle 内的 agent 可执行文件（打包时由 build.sh 放进去）
    static var bundledAgentPath: String {
        Bundle.main.bundleURL
            .appendingPathComponent("Contents/MacOS/daybar-agent/daybar-agent").path
    }

    static var launchAgentPath: String {
        home.appendingPathComponent("Library/LaunchAgents/\(label).plist").path
    }

    /// 后台串行队列：launchctl 与文件写入都在这里做。
    private static let ioQueue = DispatchQueue(label: "daybar.agent.launcher", qos: .userInitiated)

    // MARK: - 状态

    /// agent 是否已经在跑：连一下 socket 最直接。
    /// （socket 文件是上次退出残留的也会被这里排除——连不上就等于没跑。）
    static func isRunning() -> Bool {
        let s = UnixSocket()
        defer { s.close() }
        return (try? s.connect(path: socketPath)) != nil
    }

    // MARK: - 拉起

    /// 确保 agent 在跑。返回 true 表示 socket 已经能连上。
    @discardableResult
    static func ensureRunning(timeout: TimeInterval = 10) async -> Bool {
        if isRunning() { return true }

        let install = await installLaunchAgent()
        if install.installed {
            _ = await startViaLaunchctl(reload: install.changed)
            if await waitUntilReady(timeout: timeout) { return true }
        }
        // 兜底：直接 spawn bundle 内的 agent
        await spawnDirect()
        return await waitUntilReady(timeout: timeout)
    }

    /// App 启动时调用：把 LaunchAgent 装好并加载。
    ///
    /// 为什么要跟「agent 是否已在跑」分开：agent 可能是上一次运行残留的孤儿进程
    /// （主程序上次直接 spawn 的），它占着单实例锁。这时候如果因为「agent 在跑」就
    /// 跳过安装，登录自启的注册就丢了——重启电脑后 agent 不会自己起来。
    static func bootstrap() async {
        let install = await installLaunchAgent()
        guard install.installed else { return }
        _ = await startViaLaunchctl(reload: install.changed)
    }

    /// 把正在跑的 agent **换掉**：先杀再起（`kickstart -k`）。
    ///
    /// 只在「装了新版本、后台跑的还是旧的」这一种情况下用一次。
    ///
    /// ⚠️ 别把这个用在重连路径上：重连每 5 秒跑一次，
    /// 每次都 `-k` 的话 agent 刚起来就被自己人杀掉，永远起不来。
    /// 这里是一次性的、由版本比对触发的重启，语义完全不同。
    @discardableResult
    static func restartAgent() async -> Bool {
        let service = "gui/\(getuid())/\(label)"
        let r = await runLaunchctl(["kickstart", "-k", service])
        return r.status == 0
    }

    /// agent 掉了时调用：服务还加载着就 kickstart，否则重新 bootstrap。
    ///
    /// ⚠️ 这里**不能用 `kickstart -k`**（-k = kill 后重启）。重连定时器每 5 秒跑一次，
    /// 而 agent 从被拉起到 socket 就绪要好几秒；带 -k 的话每次重连都会把正在启动的
    /// agent 杀掉再拉一个新的，agent 永远起不来。表现为 launchd 的 `runs` 一直涨、
    /// socket 一直 connection refused、launchd 的 KeepAlive 根本没机会生效。
    ///
    /// job 已经加载着 → launchd 的 KeepAlive 本来就会负责重启它，这里只需要 nudge 一下；
    /// 没加载 → 装 plist 再 bootstrap。
    @discardableResult
    static func relaunch() async -> Bool {
        let service = "gui/\(getuid())/\(label)"
        if await runLaunchctl(["print", service]).status == 0 {
            _ = await runLaunchctl(["kickstart", service])
            return true
        }
        let install = await installLaunchAgent()
        guard install.installed else { return false }
        return await startViaLaunchctl(reload: install.changed)
    }

    /// 等 socket 出现（agent 起来需要一点时间）。
    static func waitUntilReady(timeout: TimeInterval = 10) async -> Bool {
        let deadline = Date().addingTimeInterval(timeout)
        while Date() < deadline {
            if isRunning() { return true }
            try? await Task.sleep(nanoseconds: 300_000_000)
        }
        return false
    }

    // MARK: - LaunchAgent

    /// 写 ~/Library/LaunchAgents/top.daybar.app.agent.plist。
    ///
    /// 返回值：
    ///   · installed —— 是否成功写入（false 表示 bundle 里没有 agent 可执行文件等）
    ///   · changed   —— 内容是否变了。变了就必须让 launchd 重新加载这个 job，
    ///                  否则 launchd 还在用旧的 ProgramArguments（.app 挪过位置时最典型）。
    @discardableResult
    static func installLaunchAgent() async -> (installed: Bool, changed: Bool) {
        await withCheckedContinuation { cont in
            ioQueue.async {
                cont.resume(returning: installLaunchAgentBlocking())
            }
        }
    }

    private static func installLaunchAgentBlocking() -> (installed: Bool, changed: Bool) {
        let exe = bundledAgentPath
        guard FileManager.default.isExecutableFile(atPath: exe) else { return (false, false) }

        let content = launchAgentPlist(executable: exe)
        let url = URL(fileURLWithPath: launchAgentPath)

        // 内容没变就别重写：plist 变了 launchd 需要重新加载，反而更啰嗦
        if let existing = try? String(contentsOf: url, encoding: .utf8), existing == content {
            return (true, false)
        }
        do {
            try FileManager.default.createDirectory(
                at: home.appendingPathComponent("Library/LaunchAgents"),
                withIntermediateDirectories: true)
            try content.write(to: url, atomically: true, encoding: .utf8)
            return (true, true)
        } catch {
            return (false, false)
        }
    }

    /// 让 launchd 把这个 job 跑起来。
    ///
    /// `reload` 传 true 表示 plist 内容变了（比如 .app 换了位置），必须先 bootout 再
    /// bootstrap，否则 launchd 会继续用旧的 ProgramArguments。
    ///
    /// ⚠️ `reload` 传 false 时**绝不能先 bootout**：那会把 launchd 刚拉起来的 agent 杀掉。
    /// 启动流程里 bootstrap() 和 ensureRunning() 都会走到这里，bootout 两次的结果是
    /// agent 被自己人杀掉 → ensureRunning 等不到 socket → 回退到 spawnDirect() →
    /// agent 变成主程序的子进程，launchd 不再监管它（崩了也不会自动重启）。
    @discardableResult
    static func startViaLaunchctl(reload: Bool) async -> Bool {
        let uid = getuid()
        let domain = "gui/\(uid)"
        let service = "\(domain)/\(label)"

        if reload {
            // 先卸载旧的（没加载过会报错，忽略）
            _ = await runLaunchctl(["bootout", service])
            let boot = await runLaunchctl(["bootstrap", domain, launchAgentPath])
            if boot.status != 0 {
                // bootstrap 失败时再试一次 kickstart（plist 之前就加载过的情况）
                let kick = await runLaunchctl(["kickstart", "-k", service])
                return kick.status == 0
            }
            _ = await runLaunchctl(["enable", service])
            return true
        }

        // plist 没变：job 已经加载着就别动它（agent 可能正跑着），
        // 没加载才 bootstrap。
        if await runLaunchctl(["print", service]).status == 0 {
            _ = await runLaunchctl(["enable", service])
            return true
        }
        let boot = await runLaunchctl(["bootstrap", domain, launchAgentPath])
        if boot.status != 0 {
            let kick = await runLaunchctl(["kickstart", "-k", service])
            return kick.status == 0
        }
        _ = await runLaunchctl(["enable", service])
        return true
    }

    private static func launchAgentPlist(executable: String) -> String {
        let logDir = home.appendingPathComponent("Library/Logs/DayBar").path
        return """
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
        \t<key>Label</key><string>\(label)</string>
        \t<key>ProgramArguments</key>
        \t<array><string>\(executable)</string></array>
        \t<key>RunAtLoad</key><true/>
        \t<key>KeepAlive</key>
        \t<dict>
        \t\t<!-- 只在非正常退出时重启：抢不到单实例锁时 agent 是正常退出（0），
        \t\t     这时反复重启只会白刷日志。 -->
        \t\t<key>SuccessfulExit</key><false/>
        \t</dict>
        \t<key>ProcessType</key><string>Background</string>
        \t<key>StandardOutPath</key><string>\(logDir)/agent.out.log</string>
        \t<key>StandardErrorPath</key><string>\(logDir)/agent.err.log</string>
        \t<key>EnvironmentVariables</key>
        \t<dict>
        \t\t<key>HOME</key><string>\(home.path)</string>
        \t</dict>
        \t</dict>
        \t</plist>
        """
    }

    // MARK: - 直接 spawn（兜底）

    /// 直接启动 bundle 内的 agent。进程会被 launchd 收养，主程序退出后继续跑。
    static func spawnDirect() async {
        await withCheckedContinuation { cont in
            ioQueue.async {
                spawnDirectBlocking()
                cont.resume(returning: ())
            }
        }
    }

    private static func spawnDirectBlocking() {
        let exe = bundledAgentPath
        guard FileManager.default.isExecutableFile(atPath: exe) else { return }

        let p = Process()
        p.executableURL = URL(fileURLWithPath: exe)
        p.standardOutput = FileHandle.nullDevice
        p.standardError = FileHandle.nullDevice
        p.standardInput = FileHandle.nullDevice
        do {
            try p.run()
            spawned.append(p)
        } catch {
            // 拉不起来就交由上层显示「未连接」
        }
    }

    /// 持有 spawn 出来的进程句柄，避免被过早回收。
    /// 只在 ioQueue 上访问。
    private static var spawned: [Process] = []

    // MARK: - launchctl 调用

    /// 跑 launchctl，**在后台队列上**（不在 MainActor）。
    private static func runLaunchctl(_ args: [String]) async -> (status: Int32, output: String) {
        await withCheckedContinuation { cont in
            ioQueue.async {
                cont.resume(returning: runLaunchctlBlocking(args))
            }
        }
    }

    private static func runLaunchctlBlocking(_ args: [String]) -> (status: Int32, output: String) {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/bin/launchctl")
        p.arguments = args
        let pipe = Pipe()
        p.standardOutput = pipe
        p.standardError = pipe
        do {
            try p.run()
        } catch {
            return (-1, error.localizedDescription)
        }
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        p.waitUntilExit()
        return (p.terminationStatus, String(data: data, encoding: .utf8) ?? "")
    }
}
