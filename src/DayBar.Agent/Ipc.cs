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
