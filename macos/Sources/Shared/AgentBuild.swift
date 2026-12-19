import Foundation

// 判断「现在跑着的 agent 是不是旧版本」。
//
// 背景：装了新版本之后，launchd 里的那个 job 并不会因为你换了 .app 就重新加载，
// 于是后台跑的 agent 还是老的那一个——界面是新的、后台是旧的，等于只升级了一半。
// 用户看到的表现是：改了功能却没生效，或者改到一半的行为。
//
// 判定方式：**拿进程启动时刻跟 bundle 里那个 agent 文件的写入时刻比**。
//
// ⚠️ 为什么不能比文件哈希（或者干脆读那个路径上的文件）：
// 旧进程的 ProcessPath 指向的还是同一个路径，而那个路径上的文件已经被换成新的了——
// 读出来的是**新**文件的哈希，比出来「一样」，永远发现不了该重启。
// 进程启动时刻骗不了人：旧进程的启动时刻必然早于新文件被写入的时刻。
//
// ⚠️ 为什么不能靠版本号：版本号是**按发布**给的，不是按构建给的——
// 同一个版本号下可以有多个构建（改一行代码就是一个新构建），
// 版本号相同不代表两份代码相同，分不出「该不该重启」。

enum AgentBuild {
    /// bundle 里那个 agent 可执行文件的修改时刻（epoch 毫秒）。
    ///
    /// nil = 取不到（文件不在、权限不足等）→ 判定为「不旧」，宁可不重启也不误杀。
    static func bundledModifiedAt() -> Int64? {
        let path = AgentLauncher.bundledAgentPath
        guard let attrs = try? FileManager.default.attributesOfItem(atPath: path),
              let mtime = attrs[.modificationDate] as? Date else { return nil }
        return Int64((mtime.timeIntervalSince1970 * 1000).rounded())
    }

    /// 正在跑的 agent 是不是旧版本？
    ///
    /// - Parameter agentStartedAt: agent 通过 meta.get 报告的启动时刻（epoch 毫秒）。
    ///   nil = 这个 agent **不报启动时刻** → 它是引入该字段之前的老构建 → 一定要换。
    static func isStale(agentStartedAt: Int64?) -> Bool {
        // bundle 里读不到 agent 文件 → 判定不了，先别动（宁可慢一拍，别误杀在跑的）。
        guard let modifiedAt = bundledModifiedAt() else { return false }
        // 不报启动时刻 = 老构建。新构建一定会报（AgentRuntime.StartedAtMs）。
        guard let agentStartedAt else { return true }
        // agent 在 bundle 写入之前就起来了 → 它跑的是写入之前的那份文件 → 旧的。
        return agentStartedAt < modifiedAt
    }
}
