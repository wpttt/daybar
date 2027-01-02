using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DayBar.Agent;

/// <summary>IPC 请求：{"id":1,"cmd":"tasks.list","args":{...}}</summary>
internal sealed class IpcRequest
{
    [JsonPropertyName("id")] public int Id { get; set; }
    [JsonPropertyName("cmd")] public string Cmd { get; set; } = "";
    [JsonPropertyName("args")] public JsonElement? Args { get; set; }
}

/// <summary>IPC 响应 / 事件：
/// 响应 {"id":1,"ok":true,"data":...} 或 {"id":1,"ok":false,"error":"..."}
/// 事件 {"event":"tasks.changed"}（无 id）
/// </summary>
internal sealed class IpcResponse
{
    [JsonPropertyName("id")] public int? Id { get; set; }
    [JsonPropertyName("ok")] public bool Ok { get; set; } = true;
    [JsonPropertyName("data")] public JsonElement? Data { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
    [JsonPropertyName("event")] public string? Event { get; set; }
}

/// <summary>与 Swift 侧 TaskDTO 对应。</summary>
internal sealed class TaskDTO
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("uid")] public string Uid { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("notes")] public string Notes { get; set; } = "";
    [JsonPropertyName("category")] public string Category { get; set; } = "";
    [JsonPropertyName("priority")] public int Priority { get; set; }
    [JsonPropertyName("project")] public string? Project { get; set; }
    [JsonPropertyName("hasDeadline")] public bool HasDeadline { get; set; }
    [JsonPropertyName("startAt")] public long? StartAt { get; set; }
    [JsonPropertyName("dueAt")] public long? DueAt { get; set; }
    [JsonPropertyName("softDue")] public long? SoftDue { get; set; }
    [JsonPropertyName("isDone")] public bool IsDone { get; set; }
    [JsonPropertyName("doneAt")] public long? DoneAt { get; set; }
    [JsonPropertyName("createdAt")] public long? CreatedAt { get; set; }
    [JsonPropertyName("subtasks")] public List<SubtaskDTO> Subtasks { get; set; } = new();
}

internal sealed class SubtaskDTO
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("uid")] public string Uid { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("isDone")] public bool IsDone { get; set; }
    [JsonPropertyName("doneAt")] public long? DoneAt { get; set; }
}

/// <summary>与 Swift 侧 ReminderEvent 对应：一次到期提醒。</summary>
internal sealed class ReminderEventDTO
{
    [JsonPropertyName("task")] public TaskDTO Task { get; set; } = new();
    /// <summary>提醒档位：1=提前一天 2=提前一小时 3=提前15分钟 4=到期 5~9=逾期第1~5小时。</summary>
    [JsonPropertyName("stage")] public int Stage { get; set; }
    /// <summary>一句话说明，如「还有 15 分钟到期」。</summary>
    [JsonPropertyName("headline")] public string Headline { get; set; } = "";
    /// <summary>补充信息，如「12月15日 11:08」。</summary>
    [JsonPropertyName("detail")] public string Detail { get; set; } = "";
}

/// <summary>与 Swift 侧 SettingsDTO 对应。</summary>
internal sealed class SettingsDTO
{
    [JsonPropertyName("fontScale")] public double FontScale { get; set; } = 1.0;
    [JsonPropertyName("darkTheme")] public bool DarkTheme { get; set; }
    /// <summary>macOS 专用外观模式：system / light / dark（跟随系统 / 强制浅色 / 强制深色）。</summary>
    [JsonPropertyName("themeMode")] public string ThemeMode { get; set; } = "system";
    [JsonPropertyName("textColorIndex")] public int TextColorIndex { get; set; }
    [JsonPropertyName("leftNavCollapsed")] public bool LeftNavCollapsed { get; set; }
    [JsonPropertyName("remindEnabled")] public bool RemindEnabled { get; set; } = true;
    [JsonPropertyName("sidebarOpacity")] public double SidebarOpacity { get; set; } = 0.72;
    [JsonPropertyName("sidebarBlur")] public double SidebarBlur { get; set; }
    [JsonPropertyName("sidebarRowGap")] public double SidebarRowGap { get; set; } = 6;
    [JsonPropertyName("sidebarTintMode")] public int SidebarTintMode { get; set; }
    [JsonPropertyName("sidebarLocked")] public bool SidebarLocked { get; set; } = true;
    [JsonPropertyName("sidebarCalendarMode")] public bool SidebarCalendarMode { get; set; }
}

/// <summary>与 Swift 侧 SyncStatusDTO 对应。</summary>
internal sealed class SyncStatusDTO
{
    [JsonPropertyName("state")] public string State { get; set; } = "disabled";
    [JsonPropertyName("serverUrl")] public string? ServerUrl { get; set; }
    [JsonPropertyName("account")] public string? Account { get; set; }
    [JsonPropertyName("lastSyncAt")] public long? LastSyncAt { get; set; }
    [JsonPropertyName("lastError")] public string? LastError { get; set; }
    [JsonPropertyName("pendingOps")] public int? PendingOps { get; set; }
    /// <summary>最近一次失败是不是「登录已过期」（需要用户重新登录）。</summary>
    [JsonPropertyName("authExpired")] public bool AuthExpired { get; set; }
}

/// <summary>与 Swift 侧 ConflictDTO 对应。</summary>
internal sealed class ConflictDTO
{
    [JsonPropertyName("entity")] public string Entity { get; set; } = "";
    [JsonPropertyName("entityId")] public string EntityId { get; set; } = "";
    [JsonPropertyName("reason")] public string Reason { get; set; } = "";
    [JsonPropertyName("at")] public long? At { get; set; }
    [JsonPropertyName("payload")] public string? Payload { get; set; }
}

/// <summary>与 Swift 侧 QuickParseDTO 对应。</summary>
internal sealed class QuickParseDTO
{
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("hasDeadline")] public bool HasDeadline { get; set; }
    [JsonPropertyName("startAt")] public long? StartAt { get; set; }
    [JsonPropertyName("dueAt")] public long? DueAt { get; set; }
    [JsonPropertyName("category")] public string Category { get; set; } = "工作";
    [JsonPropertyName("priority")] public int Priority { get; set; }
    [JsonPropertyName("project")] public string? Project { get; set; }
    [JsonPropertyName("summary")] public string Summary { get; set; } = "";
}

/// <summary>与 Swift 侧 MetaDTO 对应：全局业务常量（分类、优先级文案、本周边界）。</summary>
internal sealed class MetaDTO
{
    /// <summary>分类列表（固定顺序）。</summary>
    [JsonPropertyName("categories")] public List<string> Categories { get; set; } = new();
    /// <summary>优先级文案，下标即 priority 值：0 高 / 1 中 / 2 低。</summary>
    [JsonPropertyName("priorityNames")] public List<string> PriorityNames { get; set; } = new();
    /// <summary>今天（本地自然日），格式 yyyy-MM-dd。</summary>
    [JsonPropertyName("today")] public string Today { get; set; } = "";
    /// <summary>本周一，格式 yyyy-MM-dd。</summary>
    [JsonPropertyName("weekStart")] public string WeekStart { get; set; } = "";
    /// <summary>本周日，格式 yyyy-MM-dd。</summary>
    [JsonPropertyName("weekEnd")] public string WeekEnd { get; set; } = "";
    /// <summary>agent 进程的启动时刻（epoch 毫秒）。</summary>
    /// <remarks>
    /// 主程序拿它跟 bundle 里那个 agent 文件的写入时刻比：
    /// 启动时刻更早 → 现在跑的还是旧版本的 agent，需要把它重启掉。
    /// </remarks>
    [JsonPropertyName("startedAt")] public long? StartedAt { get; set; }
}

/// <summary>tasks.grouped 的返回：六个分组。</summary>
internal sealed class TaskGroupsDTO
{
    [JsonPropertyName("groups")] public List<TaskGroupDTO> Groups { get; set; } = new();
}

/// <summary>tasks.sorted 的返回：排好序的扁平列表。</summary>
internal sealed class TaskListDTO
{
    [JsonPropertyName("tasks")] public List<TaskDTO> Tasks { get; set; } = new();
}

/// <summary>tasks.stats 的返回：汇总统计（复盘页 / 已完成页 / 菜单栏计数）。</summary>
internal sealed class TaskStatsDTO
{
    /// <summary>已完成任务总数（统计时段内）。</summary>
    [JsonPropertyName("doneCount")] public int DoneCount { get; set; }
    /// <summary>已逾期的任务数。当前状态，不随时段变。</summary>
    [JsonPropertyName("overdueCount")] public int OverdueCount { get; set; }
    /// <summary>未完成任务总数。当前状态，不随时段变。</summary>
    [JsonPropertyName("pendingCount")] public int PendingCount { get; set; }
    /// <summary>柱状图：最近 N 天（含今天）的完成数，从最早的一天排起。</summary>
    [JsonPropertyName("week")] public List<StatsDayDTO> Week { get; set; } = new();
    /// <summary>已完成的分类分布（固定分类在前，其余按名字排序）。</summary>
    [JsonPropertyName("categories")] public List<StatsCategoryDTO> Categories { get; set; } = new();
    /// <summary>已完成的项目分布（按数量倒序；没填项目的归到「未填项目」）。</summary>
    [JsonPropertyName("projects")] public List<StatsProjectDTO> Projects { get; set; } = new();
    /// <summary>已完成的任务（按完成时刻倒序）。</summary>
    [JsonPropertyName("done")] public List<TaskDTO> Done { get; set; } = new();
    /// <summary>最近完成的若干条（只含有完成时刻的，按完成时刻倒序）。</summary>
    [JsonPropertyName("recentDone")] public List<TaskDTO> RecentDone { get; set; } = new();
    /// <summary>本次统计用的时段（天）：0 = 全部时间。</summary>
    [JsonPropertyName("rangeDays")] public int RangeDays { get; set; }
}

/// <summary>某一天的完成数。</summary>
internal sealed class StatsDayDTO
{
    /// <summary>这一天的自然日零点（epoch 毫秒）。</summary>
    [JsonPropertyName("dayKey")] public long DayKey { get; set; }
    /// <summary>这一天完成的任务数。</summary>
    [JsonPropertyName("count")] public int Count { get; set; }
}

/// <summary>某个分类的已完成数。</summary>
internal sealed class StatsCategoryDTO
{
    /// <summary>分类名。</summary>
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    /// <summary>该分类已完成的任务数。</summary>
    [JsonPropertyName("count")] public int Count { get; set; }
}

/// <summary>某个项目的已完成数。</summary>
internal sealed class StatsProjectDTO
{
    /// <summary>项目名（没填项目的任务是「未填项目」）。</summary>
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    /// <summary>该项目已完成的任务数。</summary>
    [JsonPropertyName("count")] public int Count { get; set; }
}

/// tasks.overview 的返回：概览页的三面板任务列表与全年任务日历的每日计数。
///
/// 与 tasks.stats 分开：tasks.stats 的语义一个字没动，这里是**新增**的命令。
/// 统计规则在 Core 的 OverviewStats 里，与 Windows 端概览页同一份实现。
internal sealed class OverviewDTO
{
    /// 已完成的任务（完成时间倒序）。
    [JsonPropertyName("done")] public List<TaskDTO> Done { get; set; } = new();
    /// 已逾期的任务（截止时间升序）。
    [JsonPropertyName("overdue")] public List<TaskDTO> Overdue { get; set; } = new();
    /// 未完成的任务（含逾期；逾期优先，再按时间升序）。
    [JsonPropertyName("pending")] public List<TaskDTO> Pending { get; set; } = new();
    /// 全年任务日历：每天的任务数（只含有任务的日子，按日期升序）。
    [JsonPropertyName("yearHeat")] public List<OverviewHeatDTO> YearHeat { get; set; } = new();
    /// 热力图实际统计的自然年（请求的 year，或今天所在年）。
    [JsonPropertyName("heatYear")] public int HeatYear { get; set; }
    /// 本次统计用的时段（天）：0 = 全部时间。
    [JsonPropertyName("rangeDays")] public int RangeDays { get; set; }
}

/// 全年热力图的一天。
internal sealed class OverviewHeatDTO
{
    /// 这一天的自然日零点（epoch 毫秒）。
    [JsonPropertyName("dayKey")] public long DayKey { get; set; }
    /// 这一天上的任务数。
    [JsonPropertyName("count")] public int Count { get; set; }
}

/// <summary>tasks.calendar 的返回：按天聚合好的日历数据。</summary>
internal sealed class CalendarDTO
{
    /// <summary>请求的月份（yyyy-MM）。</summary>
    [JsonPropertyName("month")] public string Month { get; set; } = "";
    /// <summary>顶部的统计（待办数、逾期数）。</summary>
    [JsonPropertyName("summary")] public CalendarSummaryDTO Summary { get; set; } = new();
    /// <summary>有任务的日子（按日期升序）。</summary>
    [JsonPropertyName("days")] public List<CalendarDayDTO> Days { get; set; } = new();
    /// <summary>这个月的横条一共用了几条泳道（道号从 0 起）。</summary>
    [JsonPropertyName("laneCount")] public int LaneCount { get; set; }
}

/// <summary>日历顶部的统计。</summary>
internal sealed class CalendarSummaryDTO
{
    /// <summary>未完成的任务总数。</summary>
    [JsonPropertyName("pending")] public int Pending { get; set; }
    /// <summary>已逾期的任务数。</summary>
    [JsonPropertyName("overdue")] public int Overdue { get; set; }
}

/// <summary>某一天的数据。</summary>
internal sealed class CalendarDayDTO
{
    /// <summary>这一天的自然日零点（epoch 毫秒）——客户端用它按天查表。</summary>
    [JsonPropertyName("dayKey")] public long DayKey { get; set; }
    /// <summary>当天所有项（含跨天任务），按「未完成 → 优先级 → 标题」排好。</summary>
    [JsonPropertyName("items")] public List<CalendarItemDTO> Items { get; set; } = new();
    /// <summary>当天要画横条的跨天任务，按「起点 → 优先级 → 标题」排好。</summary>
    [JsonPropertyName("bars")] public List<CalendarBarDTO> Bars { get; set; } = new();
}

/// <summary>日历里的一项（跨天任务在它经过的每一天各出现一次）。</summary>
internal sealed class CalendarItemDTO
{
    [JsonPropertyName("task")] public TaskDTO Task { get; set; } = new();
    /// <summary>区间起点（本地自然日零点，epoch 毫秒）。</summary>
    [JsonPropertyName("from")] public long From { get; set; }
    /// <summary>区间终点（本地自然日零点，epoch 毫秒）。</summary>
    [JsonPropertyName("to")] public long To { get; set; }
    /// <summary>是否跨天任务（画横条而不是圆点）。</summary>
    [JsonPropertyName("isMultiDay")] public bool IsMultiDay { get; set; }
}

/// <summary>日历里的一段横条（一定是跨天任务）。</summary>
internal sealed class CalendarBarDTO
{
    [JsonPropertyName("task")] public TaskDTO Task { get; set; } = new();
    /// <summary>区间起点（本地自然日零点，epoch 毫秒）。</summary>
    [JsonPropertyName("from")] public long From { get; set; }
    /// <summary>区间终点（本地自然日零点，epoch 毫秒）。</summary>
    [JsonPropertyName("to")] public long To { get; set; }
    /// <summary>
    /// 泳道号：同一条跨天任务在它经过的每一天都拿到同一个道号，
    /// 客户端据此把横条排在固定的一行上，跨格拼起来是直的。
    /// </summary>
    [JsonPropertyName("lane")] public int Lane { get; set; }
}

/// <summary>tasks.gantt 的返回：时间窗里可见的任务条，按分类分组。</summary>
internal sealed class GanttDTO
{
    [JsonPropertyName("groups")] public List<GanttGroupDTO> Groups { get; set; } = new();
}

/// <summary>甘特图里的一个分类分组。</summary>
internal sealed class GanttGroupDTO
{
    [JsonPropertyName("category")] public string Category { get; set; } = "";
    [JsonPropertyName("rows")] public List<GanttRowDTO> Rows { get; set; } = new();
}

/// <summary>甘特图里的一条任务。</summary>
internal sealed class GanttRowDTO
{
    [JsonPropertyName("task")] public TaskDTO Task { get; set; } = new();
    /// <summary>起点（相对时间窗左端的天偏移）。</summary>
    [JsonPropertyName("from")] public int From { get; set; }
    /// <summary>终点（相对时间窗左端的天偏移）。</summary>
    [JsonPropertyName("to")] public int To { get; set; }
    /// <summary>是否只是一个小方点（没有截止时间的任务）。</summary>
    [JsonPropertyName("isPoint")] public bool IsPoint { get; set; }
}

/// <summary>JSON 工具：序列化选项与 epoch 毫秒换算。</summary>
internal static class IpcJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = null,
    };

    public static byte[] Encode<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, Options);

    public static T? Decode<T>(byte[] data) => JsonSerializer.Deserialize<T>(data, Options);

    /// <summary>本地时间 → epoch 毫秒。DateTime 若是 Unspecified 按本地时间理解。</summary>
    public static long? Ms(DateTime? d)
    {
        if (!d.HasValue)
            return null;
        var dt = d.Value;
        if (dt.Kind == DateTimeKind.Unspecified)
            dt = DateTime.SpecifyKind(dt, DateTimeKind.Local);
        return (long)Math.Round((dt.ToUniversalTime() - DateTime.UnixEpoch).TotalMilliseconds);
    }

    /// <summary>epoch 毫秒 → 本地时间。</summary>
    public static DateTime? FromMs(long? ms)
    {
        if (!ms.HasValue)
            return null;
        return DateTime.UnixEpoch.AddMilliseconds(ms.Value).ToLocalTime();
    }
}
