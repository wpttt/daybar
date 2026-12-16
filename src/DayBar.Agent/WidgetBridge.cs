using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using DayBar.Services;

namespace DayBar.Agent;

/// <summary>
/// 小组件桥：把任务快照写给 WidgetKit 扩展，并执行扩展写下的命令。
///
/// 沙盒约束（实测结论，见 docs/macOS开发计划.md）：
///   · WidgetKit 扩展强制 App Sandbox，主程序够不到扩展的沙盒；
///   · 沙盒进程的 HOME 被重定向到 ~/Library/Containers/&lt;widget-id&gt;/Data；
///   · 免费 Apple 账号拿不到 App Group entitlement。
/// 所以共享通道是「主程序直接写扩展的容器目录」——主程序未沙盒化，写得到；
/// 扩展在自己的容器里用相对路径读，拿到的是同一个文件。
///
/// 扩展侧是纯展示 + 一条命令，不含业务逻辑，也不碰 SQLite：
/// 数据库的唯一写入者始终是 agent。
/// </summary>
internal sealed class WidgetBridge
{
    private readonly Func<List<TaskGroupDTO>> _snapshotSource;
    private readonly Action<WidgetCommand> _execute;
    /// <summary>快照内容真的变了时回调（用于通知 GUI 去刷新小组件时间线）。</summary>
    private readonly Action? _onChanged;
    private readonly object _gate = new();
    private DateTime _lastSnapshot = DateTime.MinValue;
    private string? _lastGroupsJson;

    public WidgetBridge(
        Func<List<TaskGroupDTO>> snapshotSource,
        Action<WidgetCommand> execute,
        Action? onChanged = null)
    {
        _snapshotSource = snapshotSource;
        _execute = execute;
        _onChanged = onChanged;
    }

    /// <summary>写出快照。内容没变就不重复写，避免小组件被无谓地刷新。</summary>
    /// <remarks>
    /// 注意：分组是按**当前时间**算的（「今日到期」「本周内」），
    /// 所以即使任务数据没动，过了某个截止时间分组也会变。
    /// 因此调用方要周期性调用本方法，不能只在数据变更时写。
    /// </remarks>
    public void WriteSnapshot(bool force = false)
    {
        // 取数据必须在 _gate 之外：_snapshotSource 要拿 vm 的锁，
        // 而本类的锁必须排在 vm 之后（见 Program.cs 里的锁顺序说明）。
        List<TaskGroupDTO> groups;
        try
        { groups = _snapshotSource(); }
        catch (Exception ex) { Log.Err("WidgetSnapshot", ex); return; }

        lock (_gate)
        {
            try
            {
                if (!force && DateTime.Now - _lastSnapshot < TimeSpan.FromSeconds(2))
                    return;
                _lastSnapshot = DateTime.Now;

                // 只比较分组内容（updatedAt 每次都变，比了也没意义）
                var groupsJson = JsonSerializer.Serialize(groups, WidgetJson.Options);
                if (!force && groupsJson == _lastGroupsJson)
                    return;
                _lastGroupsJson = groupsJson;

                var payload = new WidgetSnapshot
                {
                    UpdatedAt = DateTimeOffset.Now.ToUnixTimeMilliseconds(),
                    Groups = groups,
                };
                var json = JsonSerializer.Serialize(payload, WidgetJson.Options);
                Directory.CreateDirectory(AgentPaths.WidgetSharedDir);
                // 先写临时文件再改名，避免小组件读到写了一半的 JSON
                var tmp = AgentPaths.WidgetSnapshotPath + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, AgentPaths.WidgetSnapshotPath, overwrite: true);

                // 内容变了 → 告诉 GUI 去 reloadAllTimelines（WidgetKit 只有 .app 进程能调）
                _onChanged?.Invoke();
            }
            catch (Exception ex)
            {
                Log.Err("WidgetSnapshot", ex);
            }
        }
    }

    /// <summary>取走扩展写下的命令并执行。</summary>
    public void PollCommands()
    {
        List<WidgetCommand>? cmds = null;
        string? claimed = null;

        lock (_gate)
        {
            try
            {
                var path = AgentPaths.WidgetCommandsPath;
                Log.Info($"widget poll path={path} exists={File.Exists(path)}");
                if (!File.Exists(path))
                    return;

                // 先改名再读：扩展即使此刻写入新命令，也不会被这次处理吞掉
                claimed = path + ".processing";
                try
                { File.Move(path, claimed, overwrite: true); }
                catch (IOException) { return; }   // 另一个线程正在处理

                try
                {
                    var json = File.ReadAllText(claimed);
                    Log.Info($"widget commands: {json}");
                    cmds = JsonSerializer.Deserialize<List<WidgetCommand>>(json, WidgetJson.Options);
                    Log.Info($"widget commands parsed: {cmds?.Count ?? -1}");
                }
                catch (Exception ex)
                {
                    Log.Err("WidgetCommands", ex);
                }
            }
            catch (Exception ex)
            {
                Log.Err("WidgetCommands", ex);
            }
        }

        // 执行命令放在锁之外：命令会改 vm（要拿 vm 的锁），
        // 而 vm 的锁必须排在本类的锁之前，否则两条路径会互等。
        if (cmds != null)
        {
            foreach (var c in cmds)
            {
                try
                { _execute(c); }
                catch (Exception ex) { Log.Err("WidgetCommand", ex); }
            }
        }

        if (claimed != null)
        {
            try
            { File.Delete(claimed); }
            catch { }
        }
    }
}

/// <summary>小组件快照（主程序 → 扩展）。</summary>
internal sealed class WidgetSnapshot
{
    [JsonPropertyName("updatedAt")] public long UpdatedAt { get; set; }
    [JsonPropertyName("groups")] public List<TaskGroupDTO> Groups { get; set; } = new();
}

/// <summary>一组任务（对应 Windows 常驻条的一个分组）。</summary>
internal sealed class TaskGroupDTO
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("tasks")] public List<WidgetTaskDTO> Tasks { get; set; } = new();
}

/// <summary>小组件里的单条任务（只带渲染需要的字段）。</summary>
internal sealed class WidgetTaskDTO
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("uid")] public string Uid { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("category")] public string Category { get; set; } = "";
    [JsonPropertyName("priority")] public int Priority { get; set; }
    [JsonPropertyName("hasDeadline")] public bool HasDeadline { get; set; }
    [JsonPropertyName("dueAt")] public long? DueAt { get; set; }
    [JsonPropertyName("isDone")] public bool IsDone { get; set; }
}

/// <summary>扩展 → 主程序的命令。</summary>
internal sealed class WidgetCommand
{
    /// <summary>toggleDone / openTask</summary>
    [JsonPropertyName("op")] public string Op { get; set; } = "";
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("uid")] public string Uid { get; set; } = "";
}

internal static class WidgetJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = null,
    };
}
