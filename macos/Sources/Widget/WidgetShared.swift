import Foundation

// 小组件与 agent 之间的数据契约。
//
// 沙盒约束（实测）：WidgetKit 扩展强制 App Sandbox，NSHomeDirectory() 被重定向到
// ~/Library/Containers/top.daybar.app.widget/Data。主程序未沙盒化，直接写这个目录，
// 两边指向同一个文件。详见 docs/macOS开发计划.md。

struct WidgetSnapshot: Codable {
    var updatedAt: Int64
    var groups: [WidgetGroup]
}

struct WidgetGroup: Codable, Identifiable {
    var key: String
    var title: String
    var tasks: [WidgetTask]
    var id: String { key }
}

struct WidgetTask: Codable, Identifiable {
    var id: Int64
    var uid: String
    var title: String
    var category: String
    var priority: Int
    var hasDeadline: Bool
    var dueAt: Int64?
    var isDone: Bool

    var due: Date? {
        guard let dueAt else { return nil }
        return Date(timeIntervalSince1970: Double(dueAt) / 1000)
    }

    var isOverdue: Bool {
        guard !isDone, hasDeadline, let due else { return false }
        return due < Date()
    }
}

/// 小组件命令（写给 agent 执行）。
struct WidgetCommand: Codable {
    var op: String
    var id: Int64?
    var uid: String?
}

enum WidgetShared {
    /// 小组件沙盒内可见的共享目录（= 容器内的 Application Support/DayBar）。
    static var sharedDir: String {
        // 离线渲染工具（Tools/WidgetPreview.swift）不在沙盒里，
        // NSHomeDirectory() 指向真实家目录，读不到容器里的文件，
        // 所以给它一个环境变量口子直接指到容器路径。
        if let override = ProcessInfo.processInfo.environment["DAYBAR_WIDGET_DIR"], !override.isEmpty {
            return override
        }
        return NSHomeDirectory() + "/Library/Application Support/DayBar"
    }

    static var snapshotURL: URL {
        URL(fileURLWithPath: sharedDir).appendingPathComponent("widget-snapshot.json")
    }

    static var commandsURL: URL {
        URL(fileURLWithPath: sharedDir).appendingPathComponent("widget-commands.json")
    }

    static func loadSnapshot() -> WidgetSnapshot? {
        guard let data = try? Data(contentsOf: snapshotURL) else { return nil }
        return try? JSONDecoder().decode(WidgetSnapshot.self, from: data)
    }

    /// 追加一条命令。写临时文件再改名，避免 agent 读到写了一半的内容。
    static func enqueue(_ cmd: WidgetCommand) {
        let url = commandsURL
        var existing: [WidgetCommand] = []
        if let data = try? Data(contentsOf: url),
           let list = try? JSONDecoder().decode([WidgetCommand].self, from: data) {
            existing = list
        }
        existing.append(cmd)

        guard let encoded = try? JSONEncoder().encode(existing) else { return }
        try? FileManager.default.createDirectory(
            at: URL(fileURLWithPath: sharedDir), withIntermediateDirectories: true)
        let tmp = url.appendingPathExtension("tmp")
        do {
            try encoded.write(to: tmp)
            try FileManager.default.moveItem(at: tmp, to: url)
        } catch {
            try? encoded.write(to: url)
        }
    }
}
