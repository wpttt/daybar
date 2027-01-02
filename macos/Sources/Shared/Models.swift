import Foundation

// DayBar 数据模型 —— 与 C# 端 daybar-agent 的 IPC 契约一一对应。
//
// 约定：
//   · 日期一律用「epoch 毫秒」(Int64?)，避免时区与格式歧义；
//   · 字段名用 camelCase，与 C# 的 JsonPropertyName 对齐；
//   · 任务用 uid（跨设备稳定 id）做身份，本地 id 只在本机有效。

// MARK: - 任务

struct SubtaskDTO: Codable, Identifiable, Hashable {
    var id: Int64
    var uid: String
    var title: String
    var isDone: Bool
    var doneAt: Int64?
}

struct TaskDTO: Codable, Identifiable, Hashable {
    var id: Int64
    var uid: String
    var title: String
    var notes: String
    var category: String
    /// 0 高 / 1 中 / 2 低
    var priority: Int
    var project: String?
    /// false = 「仅起始时间」（没有结束时间，每天 09:00 提醒一次直到完成）
    var hasDeadline: Bool
    var startAt: Int64?
    var dueAt: Int64?
    /// ⚠️ 已弃用（0.2.0）：软期限下线，字段只为兼容旧数据与老客户端保留。
    /// Core 不再读写它，新保存的任务一律写 null。
    var softDue: Int64?
    var isDone: Bool
    var doneAt: Int64?
    var createdAt: Int64?
    var subtasks: [SubtaskDTO]

    var deadline: Date? { dueAt.map { Date(timeIntervalSince1970: Double($0) / 1000) } }
    var start: Date? { startAt.map { Date(timeIntervalSince1970: Double($0) / 1000) } }
    /// ⚠️ 已弃用（0.2.0）：软期限不再使用，见 `softDue`。
    var soft: Date? { softDue.map { Date(timeIntervalSince1970: Double($0) / 1000) } }
    var isOverdue: Bool {
        guard !isDone, hasDeadline, let due = deadline else { return false }
        return due < Date()
    }
    /// 状态文案（与 Core 的 TaskItem.StatusText 对齐）：已完成 / 已逾期 / 待办。
    var statusText: String {
        if isDone { return "已完成" }
        return isOverdue ? "已逾期" : "待办"
    }
    /// 时间文案（与 Core 的 TaskItem.RangeText 对齐）。
    ///
    /// Core 是唯一来源，这里照抄它的口径，免得同一件事在两个界面写成两样。
    var rangeText: String {
        if hasDeadline, let due = deadline {
            if let s = start,
               Calendar.current.startOfDay(for: s) < Calendar.current.startOfDay(for: due) {
                return "\(DayBarFormat.monthDay.string(from: s)) → \(DayBarFormat.monthDayClock.string(from: due))"
            }
            if Calendar.current.isDateInToday(due) {
                return "今天 \(DayBarFormat.clock.string(from: due))"
            }
            return DayBarFormat.monthDayClock.string(from: due)
        }
        if let s = start {
            return "起始 · \(DayBarFormat.monthDayClock.string(from: s))"
        }
        return "无期限"
    }
    var priorityLabel: String {
        switch priority {
        case 0: return "高"
        case 1: return "中"
        default: return "低"
        }
    }
    /// 子任务完成比例（0...1）；无子任务时按自身完成状态。
    var progress: Double {
        guard !subtasks.isEmpty else { return isDone ? 1 : 0 }
        let done = subtasks.filter(\.isDone).count
        return Double(done) / Double(subtasks.count)
    }
}

// MARK: - 任务悬停提示

/// 统一的任务悬停文本：标题 + 时间 + 状态。
///
/// 与 Windows 端的 Views/TaskTip.cs 一一对应——同一个任务在日历、甘特、
/// 概览面板里悬停出来的说明必须是同一套说法，不能各写各的。
enum TaskTip {
    static func text(_ task: TaskDTO) -> String {
        "\(task.title)\n时间：\(task.rangeText)\n状态：\(task.statusText)"
    }
}

// MARK: - 到期提醒

/// agent 推来的到期提醒事件。
///
/// 判定逻辑在 DayBar.Core（Windows 与 macOS 共用），那边已经把
/// 「到哪一档了」翻译成了文案，这里直接拿来弹系统通知。
struct ReminderEvent: Codable {
    var task: TaskDTO
    /// 提醒档位：1=提前一天 2=提前一小时 3=提前15分钟 4=到期 5~9=逾期第1~5小时；
    /// 100 起 = 仅起始任务的每日提醒（100 + 距首次提醒日的天数）。
    var stage: Int = 0
    /// 一句话说明，如「还有 15 分钟到期」。
    var headline: String = ""
    /// 补充信息，如「12月15日 11:08」。
    var detail: String = ""
}

// MARK: - 设置

struct SettingsDTO: Codable, Equatable {    var fontScale: Double = 1.0
    var darkTheme: Bool = false
    /// 外观模式：system（跟随系统）/ light / dark。Windows 端用 darkTheme，两套并存。
    var themeMode: String = "system"
    var textColorIndex: Int = 0
    var leftNavCollapsed: Bool = false
    var remindEnabled: Bool = true
    var sidebarOpacity: Double = 0.72
    var sidebarBlur: Double = 0
    var sidebarRowGap: Double = 6
    var sidebarTintMode: Int = 0
    var sidebarLocked: Bool = true
    var sidebarCalendarMode: Bool = false
}

// MARK: - 全局元数据（分类、优先级文案、本周边界）

struct MetaDTO: Codable {
    /// 分类列表（固定顺序）。
    var categories: [String] = []
    /// 优先级文案，下标即 priority 值：0 高 / 1 中 / 2 低。
    var priorityNames: [String] = []
    /// 今天（yyyy-MM-dd）。
    var today: String = ""
    /// 本周一（yyyy-MM-dd）。
    var weekStart: String = ""
    /// 本周日（yyyy-MM-dd）。
    var weekEnd: String = ""
    /// agent 进程的启动时刻（epoch 毫秒）。
    /// 跟 bundle 里那个 agent 文件的写入时刻比，用来发现「跑的还是旧版本」。
    var startedAt: Int64?
}

// MARK: - 分组与排序（由 agent 计算，Swift 只渲染）

/// 一个任务分组（key 供客户端判断语义，title 直接显示）。
struct TaskGroupDTO: Codable, Identifiable {
    var key: String
    var title: String
    var tasks: [TaskDTO] = []

    var id: String { key }
}

/// tasks.grouped 的返回。
struct TaskGroupsDTO: Codable {
    var groups: [TaskGroupDTO] = []
}

/// tasks.sorted 的返回。
struct TaskListDTO: Codable {
    var tasks: [TaskDTO] = []
}

// MARK: - 汇总统计（由 agent 计算，Swift 只渲染）

/// tasks.stats 的返回：复盘页的 KPI / 完成柱状图 / 分类占比 / 项目统计 /
/// 最近完成，「已完成」页的列表、菜单栏的待办计数。
struct TaskStatsDTO: Codable {
    /// 已完成任务总数（统计时段内）。
    var doneCount: Int = 0
    /// 已逾期的任务数。当前状态，不随时段变。
    var overdueCount: Int = 0
    /// 未完成任务总数。当前状态，不随时段变。
    var pendingCount: Int = 0
    /// 柱状图：最近 N 天（含今天）的完成数，从最早的一天排起。
    var week: [StatsDayDTO] = []
    /// 已完成的分类分布。
    var categories: [StatsCategoryDTO] = []
    /// 已完成的项目分布（按数量倒序；没填项目的归到「未填项目」）。
    var projects: [StatsProjectDTO] = []
    /// 已完成的任务（按完成时刻倒序）。
    var done: [TaskDTO] = []
    /// 最近完成的若干条（复盘页「任务明细」）。
    var recentDone: [TaskDTO] = []
    /// 本次统计用的时段（天）：0 = 全部时间。
    var rangeDays: Int = 0
}

/// 某一天的完成数。
struct StatsDayDTO: Codable, Identifiable {
    /// 这一天的自然日零点（epoch 毫秒）。
    var dayKey: Int64 = 0
    /// 这一天完成的任务数。
    var count: Int = 0

    var id: Int64 { dayKey }
}

/// 某个分类的已完成数。
struct StatsCategoryDTO: Codable, Identifiable {
    /// 分类名。
    var name: String = ""
    /// 该分类已完成的任务数。
    var count: Int = 0

    var id: String { name }
}

/// 某个项目的已完成数。
struct StatsProjectDTO: Codable, Identifiable {
    /// 项目名（没填项目的任务是「未填项目」）。
    var name: String = ""
    /// 该项目已完成的任务数。
    var count: Int = 0

    var id: String { name }
}

// MARK: - 概览统计（由 agent 计算，Swift 只渲染）

/// tasks.overview 的返回：概览页的三面板任务列表与全年任务日历的每日计数。
///
/// 与 tasks.stats 分开：tasks.stats 的语义一个字没动，这里是**新增**的命令。
/// 统计规则在 Core 的 OverviewStats 里，与 Windows 端概览页同一份实现。
struct OverviewDTO: Codable {
    /// 已完成的任务（完成时间倒序）。
    var done: [TaskDTO] = []
    /// 已逾期的任务（截止时间升序）。
    var overdue: [TaskDTO] = []
    /// 未完成的任务（含逾期；逾期优先，再按时间升序）。
    var pending: [TaskDTO] = []
    /// 全年任务日历：每天的任务数（只含有任务的日子）。
    var yearHeat: [OverviewHeatDTO] = []
    /// 热力图实际统计的自然年（请求的 year，或今天所在年）。
    var heatYear: Int = 0
    /// 本次统计用的时段（天）：0 = 全部时间。
    var rangeDays: Int = 0
}

/// 全年热力图的一天。
struct OverviewHeatDTO: Codable, Identifiable {
    /// 这一天的自然日零点（epoch 毫秒）。
    var dayKey: Int64 = 0
    /// 这一天上的任务数。
    var count: Int = 0

    var id: Int64 { dayKey }
}

// MARK: - 日历与甘特（由 agent 计算，Swift 只渲染）

/// tasks.calendar 的返回：按天聚合好的日历数据。
struct CalendarDTO: Codable {
    /// 请求的月份（yyyy-MM）。
    var month: String = ""
    /// 顶部的统计。
    var summary: CalendarSummaryDTO = CalendarSummaryDTO()
    /// 有任务的日子。
    var days: [CalendarDayDTO] = []
    /// 横条一共用了几条泳道（道号从 0 起）——每格留一样高的横条区，
    /// 横条才能落在整张月历的同一条基线上。
    var laneCount: Int = 0
}

/// 日历顶部的统计。
struct CalendarSummaryDTO: Codable {
    var pending: Int = 0
    var overdue: Int = 0
}

/// 某一天的数据。
struct CalendarDayDTO: Codable {
    /// 这一天的自然日零点（epoch 毫秒）——按天查表用它当键。
    var dayKey: Int64 = 0
    /// 当天所有项（含跨天任务），已排好序。
    var items: [CalendarItemDTO] = []
    /// 当天要画横条的跨天任务，已排好序。
    var bars: [CalendarBarDTO] = []
}

/// 日历里的一项（跨天任务在它经过的每一天各出现一次）。
struct CalendarItemDTO: Codable {
    var task: TaskDTO
    /// 区间起点（本地自然日零点，epoch 毫秒）。
    var from: Int64 = 0
    /// 区间终点（本地自然日零点，epoch 毫秒）。
    var to: Int64 = 0
    /// 是否跨天任务（画横条而不是圆点）。
    var isMultiDay: Bool = false
}

/// 日历里的一段横条（一定是跨天任务）。
struct CalendarBarDTO: Codable, Identifiable {
    var task: TaskDTO
    var from: Int64 = 0
    var to: Int64 = 0
    /// 泳道号：同一条跨天任务在它经过的每一天都拿到同一个道号，
    /// 客户端据此把横条排在固定的一行上，跨格拼起来是直的。
    var lane: Int = 0

    /// 同一天里一个任务只出现一段横条，用任务 id 当标识就够。
    var id: Int64 { task.id }
}

/// tasks.gantt 的返回：时间窗里可见的任务条，按分类分组。
struct GanttDTO: Codable {
    var groups: [GanttGroupDTO] = []
}

/// 甘特图里的一个分类分组。
struct GanttGroupDTO: Codable {
    var category: String = ""
    var rows: [GanttRowDTO] = []
}

/// 甘特图里的一条任务。
struct GanttRowDTO: Codable {
    var task: TaskDTO
    /// 起点（相对时间窗左端的天偏移）。
    var from: Int = 0
    /// 终点（相对时间窗左端的天偏移）。
    var to: Int = 0
    /// 是否只是一个小方点（没有截止时间的任务）。
    var isPoint: Bool = false
}

// MARK: - 同步状态

struct SyncStatusDTO: Codable {
    /// disabled / idle / syncing / offline / error
    var state: String
    var serverUrl: String?
    var account: String?
    var lastSyncAt: Int64?
    var lastError: String?
    var pendingOps: Int?
    /// 最近一次失败是不是「登录已过期」（需要用户重新登录）。
    ///
    /// 单独标出来是为了和一般错误区分开：一般错误等一会儿自己会好，
    /// 登录过期必须重新登录，界面只写「出错」会让人以为是程序坏了。
    var authExpired: Bool = false
}

struct ConflictDTO: Codable, Identifiable {
    var entity: String
    var entityId: String
    var reason: String
    var at: Int64?
    var payload: String?

    var id: String { "\(entity)/\(entityId)/\(reason)" }
}

// MARK: - 自然语言录入的解析结果

struct QuickParseDTO: Codable {
    var title: String
    var hasDeadline: Bool
    var startAt: Int64?
    var dueAt: Int64?
    var category: String
    var priority: Int
    var project: String?
    /// 给用户看的解析摘要（与 Windows 版一致）
    var summary: String
}

// MARK: - IPC 信封

struct IPCRequest: Codable {
    var id: Int
    var cmd: String
    var args: [String: JSONValue]?
}

struct IPCResponse: Codable {
    var id: Int?
    var ok: Bool
    var data: JSONValue?
    var error: String?
    /// 事件推送时携带（无 id）
    var event: String?
}

/// 任意 JSON 值——IPC 参数与返回都用它承载，避免为每个命令定义一堆包装类型。
enum JSONValue: Codable {
    case null
    case bool(Bool)
    case number(Double)
    case string(String)
    case array([JSONValue])
    case object([String: JSONValue])

    init(from decoder: Decoder) throws {
        let c = try decoder.singleValueContainer()
        if c.decodeNil() { self = .null }
        else if let v = try? c.decode(Bool.self) { self = .bool(v) }
        else if let v = try? c.decode(Double.self) { self = .number(v) }
        else if let v = try? c.decode(String.self) { self = .string(v) }
        else if let v = try? c.decode([JSONValue].self) { self = .array(v) }
        else { self = .object(try c.decode([String: JSONValue].self)) }
    }

    func encode(to encoder: Encoder) throws {
        var c = encoder.singleValueContainer()
        switch self {
        case .null: try c.encodeNil()
        case .bool(let v): try c.encode(v)
        case .number(let v): try c.encode(v)
        case .string(let v): try c.encode(v)
        case .array(let v): try c.encode(v)
        case .object(let v): try c.encode(v)
        }
    }

    // MARK: 取值便捷方法

    var stringValue: String? { if case .string(let v) = self { return v }; return nil }
    var boolValue: Bool? { if case .bool(let v) = self { return v }; return nil }
    var numberValue: Double? { if case .number(let v) = self { return v }; return nil }
    var intValue: Int? { numberValue.map { Int($0) } }
    var int64Value: Int64? { numberValue.map { Int64($0) } }
    var arrayValue: [JSONValue]? { if case .array(let v) = self { return v }; return nil }
    var objectValue: [String: JSONValue]? { if case .object(let v) = self { return v }; return nil }

    /// 解析成具体类型。
    func decode<T: Decodable>(_ type: T.Type) -> T? {
        guard let data = try? JSONEncoder().encode(self) else { return nil }
        return try? JSONDecoder().decode(type, from: data)
    }

    // MARK: 构造便捷方法

    static func of<T: Encodable>(_ value: T) -> JSONValue {
        guard let data = try? JSONEncoder().encode(value),
              let v = try? JSONDecoder().decode(JSONValue.self, from: data)
        else { return .null }
        return v
    }
}

// MARK: - 日期工具

enum Epoch {
    /// 毫秒时间戳 → Date
    static func date(_ ms: Int64?) -> Date? {
        guard let ms else { return nil }
        return Date(timeIntervalSince1970: Double(ms) / 1000)
    }

    /// Date → 毫秒时间戳
    static func ms(_ d: Date?) -> Int64? {
        guard let d else { return nil }
        return Int64((d.timeIntervalSince1970 * 1000).rounded())
    }
}
