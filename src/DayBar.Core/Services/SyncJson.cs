using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using DayBar.Models;

namespace DayBar.Services;

/// <summary>4.0 同步 DTO：与 server/daybar-api.js 的 taskDtoOf 字段一一对应（snake_case）。</summary>
public class ServerTaskDto
{
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("notes")] public string Notes { get; set; } = "";
    [JsonPropertyName("category")] public string Category { get; set; } = "";
    [JsonPropertyName("priority")] public int Priority { get; set; } = 1;
    [JsonPropertyName("project")] public string? Project { get; set; }
    [JsonPropertyName("has_deadline")] public bool HasDeadline { get; set; }
    [JsonPropertyName("start_at")] public string? StartAt { get; set; }
    [JsonPropertyName("due_at")] public string? DueAt { get; set; }
    [JsonPropertyName("soft_due")] public string? SoftDue { get; set; }
    [JsonPropertyName("repeat_rule")] public string? RepeatRule { get; set; }
    [JsonPropertyName("is_done")] public bool IsDone { get; set; }
    [JsonPropertyName("done_at")] public string? DoneAt { get; set; }
    // ⚠️ 刻意**没有** reminded_at：提醒状态是设备本地的，不该跨设备同步。
    // 以前它参与同步，结果 Windows 端提醒过就把 mac 端的提醒压掉了
    // （2026-12「同一个任务 Windows 端已经收到提醒，mac 端毫无反应」）。
    // 服务端仍然保留这个字段（列还在），客户端不再读写它。
    [JsonPropertyName("created_at")] public string? CreatedAt { get; set; }
    [JsonPropertyName("subtasks")] public List<ServerSubtaskDto> Subtasks { get; set; } = new();
}

public class ServerSubtaskDto
{
    [JsonPropertyName("uid")] public string Uid { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("is_done")] public bool IsDone { get; set; }
    [JsonPropertyName("done_at")] public string? DoneAt { get; set; }
}

public static class SyncJson
{
    /// <summary>
    /// 账号级设置键（跨设备同步）。只放「换了设备也应该一致」的偏好。
    /// 外观类键一律不在此列：它们属于设备级设置，见 <see cref="LocalOnlySettings"/>。
    /// </summary>
    public static readonly HashSet<string> AccountLevelSettings = new()
    {
        "remindEnabled",
    };

    /// <summary>
    /// 设备级（外观）设置键：只保存在本机，绝不参与云同步。
    /// 既不上传（Store.SaveSettings / SyncService 全量快照跳过），
    /// 也不接受服务器回灌（Store.ApplyServerSetting 与远端 delete 一律忽略），
    /// 因此在另一台设备上改外观不会影响本机。
    /// 窗口位置/尺寸等键（sidebarX/Y/Width*）同样不同步，但不在此列显式登记。
    /// </summary>
    public static readonly HashSet<string> LocalOnlySettings = new()
    {
        "fontScale", "textColorIndex", "darkTheme", "themeMode",
        "sidebarTintMode", "sidebarOpacity", "sidebarBlur", "sidebarRowGap",
        "sidebarLocked", "sidebarCalendarMode", "leftNavCollapsed", "leftNavWidth",
    };

    /// <summary>生成同步 UUID（hex 32，与服务端 crypto 风格一致）。</summary>
    public static string NewUid() => Guid.NewGuid().ToString("N");

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, TypeInfo<T>());

    public static T? Deserialize<T>(string json) where T : class
        => string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize(json, TypeInfo<T>());

    public static T? FromElement<T>(JsonElement? element) where T : class
        => element is null || element.Value.ValueKind == JsonValueKind.Null
            ? null
            : JsonSerializer.Deserialize(element.Value, TypeInfo<T>());

    /// <summary>把已注册类型的值转成 JsonElement（构建推送请求体用）。</summary>
    public static JsonElement ToElement<T>(T value) => JsonSerializer.SerializeToElement(value, TypeInfo<T>());

    private static JsonTypeInfo<T> TypeInfo<T>()
        => SyncJsonContext.Default.GetTypeInfo(typeof(T)) as JsonTypeInfo<T>
            ?? throw new NotSupportedException($"同步 JSON 未注册类型：{typeof(T).Name}");

    /// <summary>本地模型 → 服务器 DTO（日期用 "o" 往返格式字符串）。可选覆盖子任务列表（快照以数据库为准时使用）。</summary>
    public static ServerTaskDto ToDto(TaskItem t, List<Subtask>? overrideSubtasks = null)
    {
        var subtasks = overrideSubtasks ?? t.Subtasks;
        var dto = new ServerTaskDto
        {
            Title = t.Title ?? "",
            Notes = t.Notes ?? "",
            Category = t.Category ?? "",
            Priority = t.Priority,
            Project = t.Project,
            HasDeadline = t.HasDeadline,
            StartAt = DateStr(t.StartAt),
            DueAt = DateStr(t.DueAt),
            SoftDue = DateStr(t.SoftDue),
            RepeatRule = t.RepeatRule,
            IsDone = t.IsDone,
            DoneAt = DateStr(t.DoneAt),
            CreatedAt = DateStr(t.CreatedAt),
            Subtasks = subtasks.Select(s => new ServerSubtaskDto
            {
                Uid = s.Uid,
                Title = s.Title ?? "",
                IsDone = s.IsDone,
                DoneAt = DateStr(s.DoneAt),
            }).ToList(),
        };
        return dto;
    }

    /// <summary>服务器 DTO → 本地模型（不含本地 Id/TaskId，落库后回填）。</summary>
    public static TaskItem FromDto(ServerTaskDto dto, string uid)
    {
        var t = new TaskItem
        {
            Uid = uid,
            Title = dto.Title ?? "",
            Notes = dto.Notes ?? "",
            Category = string.IsNullOrEmpty(dto.Category) ? "工作" : dto.Category,
            Priority = dto.Priority,
            Project = dto.Project,
            HasDeadline = dto.HasDeadline,
            StartAt = ParseDate(dto.StartAt),
            DueAt = ParseDate(dto.DueAt),
            SoftDue = ParseDate(dto.SoftDue),
            RepeatRule = dto.RepeatRule,
            IsDone = dto.IsDone,
            DoneAt = ParseDate(dto.DoneAt),
            CreatedAt = ParseDate(dto.CreatedAt) ?? DateTime.Now,
        };
        foreach (var s in dto.Subtasks ?? new List<ServerSubtaskDto>())
        {
            t.Subtasks.Add(new Subtask
            {
                Uid = s.Uid,
                Title = s.Title ?? "",
                IsDone = s.IsDone,
                DoneAt = ParseDate(s.DoneAt),
            });
        }
        return t;
    }

    internal static string? DateStr(DateTime? d) => d?.ToString("o");

    internal static DateTime? ParseDate(string? s)
    {
        if (string.IsNullOrEmpty(s))
            return null;
        return DateTime.TryParse(s, null, System.Globalization.DateTimeStyles.RoundtripKind, out var d) ? d : null;
    }
}
