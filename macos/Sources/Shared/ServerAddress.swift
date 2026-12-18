import Foundation

// 同步服务器地址：只接受 https。
//
// 为什么不再接受明文 http：
//   · 服务端（server/daybar-api.js）已经把明文 http 全部 308 跳到 https，
//     客户端再走明文等于「先降级再升级」——凭据在第一跳是裸的；
//   · 「悄悄降级」比「直接拒绝」糟糕：地址写错时用户只会看到一句
//     莫名其妙的登录失败，而不是「这个地址不安全」。
//
// 所以这里直接拒绝，并把原因说清楚。

enum ServerAddress {
    /// 校验并规范化同步服务器地址。
    ///
    /// - Returns: 规范化后的地址；不合法时 url 为空串，error 是给用户看的文案。
    static func validate(_ raw: String) -> (url: String, error: String?) {
        let text = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty else {
            return ("", "请填写服务器地址。")
        }
        let lower = text.lowercased()
        if lower.hasPrefix("http://") {
            return ("", "同步地址必须使用 https://（明文 http 已被禁用）。")
        }
        guard lower.hasPrefix("https://") else {
            return ("", "服务器地址必须以 https:// 开头，例如 https://api.example.com。")
        }
        guard let url = URL(string: text), let host = url.host, !host.isEmpty else {
            return ("", "服务器地址格式不正确。")
        }
        return (text, nil)
    }
}

/// 客户端自己抛出的错误（区别于 agent 返回的错误）。
enum DayBarError: LocalizedError {
    /// 同步服务器地址不合法。
    case invalidServerAddress(String)

    var errorDescription: String? {
        switch self {
        case .invalidServerAddress(let message):
            return message
        }
    }
}
