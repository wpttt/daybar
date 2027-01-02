using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DayBar.Models;
using DayBar.Services;

namespace DayBar.Agent;

/// <summary>
/// 命令分发：把 socket 上的请求翻译成 DayBar.Core 的调用。
///
/// 这一层刻意做得很薄——所有业务规则（分组、自然语言解析、同步、冲突处理、
/// .ics 导出、备份）都在 DayBar.Core 里，与 Windows 端共用同一份实现，
/// 这里只负责参数搬运与结果整形。
/// </summary>
internal sealed class AgentCore
{
    private readonly Store _store;
    private readonly MainViewModel _vm;
    private readonly SyncService _sync;
    private readonly AgentServer _server;
    private readonly WidgetBridge _widget;
    private readonly object _gate = new();

    public AgentCore(Store store, MainViewModel vm, SyncService sync, AgentServer server, WidgetBridge widget)
    {
        _store = store;
        _vm = vm;
        _sync = sync;
        _server = server;
        _widget = widget;
    }

    public IpcResponse Dispatch(IpcRequest req)
    {
        lock (_gate)
        {
            return req.Cmd switch
            {
                "tasks.list" => Ok(TaskList()),
                "tasks.grouped" => Ok(TasksGrouped(req)),
                "tasks.sorted" => Ok(TasksSorted(req)),
                "tasks.stats" => Ok(TasksStats(req)),
                "tasks.overview" => Ok(TasksOverview(req)),
                "tasks.calendar" => Ok(TasksCalendar(req)),
                "tasks.gantt" => Ok(TasksGantt(req)),
                "tasks.add" => TasksAdd(req),
                "tasks.update" => TasksUpdate(req),
                "tasks.toggleDone" => TasksToggleDone(req),
                "tasks.remove" => TasksRemove(req),
                "tasks.toggleSubtask" => TasksToggleSubtask(req),
                "settings.get" => Ok(ToDto(_vm.Settings)),
                "settings.save" => SettingsSave(req),
                "meta.get" => Ok(Meta()),
                "quickParse" => QuickParse(req),
                "sync.status" => Ok(SyncStatus()),
                "sync.login" => SyncLogin(req),
                "sync.register" => SyncRegister(req),
                "sync.logout" => SyncLogout(),
                "sync.now" => SyncNow(),
                "conflicts.list" => Ok(ConflictList()),
                "export.ics" => ExportIcs(),
                "backup" => Backup(),
                "dataDir" => Ok(AgentPaths.DataDir),
                "ping" => Ok("pong"),
                _ => Fail($"未知命令：{req.Cmd}"),
            };
        }
    }

    // MARK: - 全局元数据

    /// <summary>
    /// 全局业务常量：分类、优先级文案、本周边界。
    ///
    /// 客户端（Swift）不再自己写一份分类表和 priorityName——
    /// 以前两边各写各的，改一次要改 8 个地方，漏一处就出现文案不一致。
    /// 这里的值来自 DayBar.Core（唯一来源）。
    /// </summary>
    private MetaDTO Meta()
    {
        return new MetaDTO
        {
            Categories = DayBarMeta.Categories.ToList(),
            PriorityNames = DayBarMeta.PriorityNames.ToList(),
            Today = DayBarMeta.Today.ToString("yyyy-MM-dd"),
            WeekStart = DayBarMeta.WeekStart.ToString("yyyy-MM-dd"),
            WeekEnd = DayBarMeta.WeekEnd.ToString("yyyy-MM-dd"),
            // 启动时刻：主程序靠它判断「跑着的 agent 是不是旧版本」。
            StartedAt = AgentRuntime.StartedAtMs,
        };
    }

    // MARK: - 任务

    private List<TaskDTO> TaskList()
    {
        // 读内存里的列表（MainViewModel 已在数据变化时 Reload）
        return _vm.Tasks.Select(ToDto).ToList();
    }

    /// <summary>
    /// 六个分组的任务列表（今日到期 / 本周内 / 以后到期 / 待安排 / 逾期 / 已完成）。
    ///
    /// 分组规则在 Core 的 TaskQuery.Grouped 里，与小组件快照同一份实现，
    /// 客户端（Swift）不再自己分一遍。
    /// </summary>
    private TaskGroupsDTO TasksGrouped(IpcRequest req)
    {
        // doneLimit 缺省 20；显式传 0 表示不限。
        var doneLimit = (int)(ReadLongOrNull(req, "doneLimit") ?? 20);
        // 菜单栏待办列表不要「已完成」组。
        var includeDone = ReadBool(req, "includeDone", true);
        var groups = TaskQuery.Grouped(_vm, doneLimit, includeDone);
        return new TaskGroupsDTO
        {
            Groups = groups.Select(g => new TaskGroupDTO
            {
                Key = g.Key,
                Title = g.Title,
                Tasks = g.Tasks.Select(ToDto).ToList(),
            }).ToList(),
        };
    }

    /// <summary>
    /// 「全部任务」页的扁平列表：按分类/项目筛选 + 可选包含已完成 + 固定排序。
    /// 排序规则在 Core 的 TaskQuery.Sorted 里。
    /// </summary>
    private TaskListDTO TasksSorted(IpcRequest req)
    {
        var category = ReadString(req, "category");
        var project = ReadString(req, "project");
        var includeDone = ReadBool(req, "includeDone", true);
        var tasks = TaskQuery.Sorted(_vm.Tasks, category, includeDone, project);
        return new TaskListDTO { Tasks = tasks.Select(ToDto).ToList() };
    }

    /// <summary>
    /// 概览页的三面板任务列表与全年任务日历计数（0.2.0 新增）。
    ///
    /// 规则在 Core 的 OverviewStats 里，与 Windows 端概览页同一份实现：
    ///   · 已完成 = 时段内完成的任务（完成时间倒序）；
    ///   · 逾期   = 时段内到期的逾期任务（截止时间升序）；
    ///   · 待办   = 时段内的未完成任务（含逾期，逾期优先）；
    ///   · 全年热力图 = 按任务覆盖日计数（含已完成，仅起始只计起始日当天）。
    ///
    /// args：days = 统计时段（天）。0 = 全部时间；7 / 30 = 近 N 天。缺省 7。
    ///       year = 热力图的自然年。缺省 0 = 今天所在年。
    ///
    /// ⚠️ 这是**只增不改**的新命令：tasks.stats 的语义一个字没动，
    /// 老客户端连上来照样能用。
    /// </summary>
    private OverviewDTO TasksOverview(IpcRequest req)
    {
        var rangeDays = (int)(ReadLongOrNull(req, "days") ?? 7);
        var year = (int)(ReadLongOrNull(req, "year") ?? 0);
        var stats = OverviewStats.Build(_vm.Tasks, DateTime.Today, rangeDays, year);
        var dto = new OverviewDTO
        {
            RangeDays = rangeDays,
            HeatYear = stats.HeatYear,
            Done = stats.Done.Select(ToDto).ToList(),
            Overdue = stats.Overdue.Select(ToDto).ToList(),
            Pending = stats.Pending.Select(ToDto).ToList(),
        };
        foreach (var kv in stats.YearHeat.OrderBy(k => k.Key))
        {
            dto.YearHeat.Add(new OverviewHeatDTO
            {
                DayKey = LocalDate.DayKey(kv.Key),
                Count = kv.Value,
            });
        }
        return dto;
    }

    /// <summary>
    /// 汇总统计：复盘页的 KPI / 完成柱状图 / 分类占比 / 项目统计 / 最近完成，
    /// 以及「已完成」页的列表与菜单栏的待办计数。
    ///
    /// 规则在 Core 的 TaskStats 里。以前这些统计散在 Swift 的几个视图里，
    /// 而且**全都写在 body 里**——每重绘一次就把全部任务重扫一遍，
    /// 复盘页光柱状图就是 7 次全量遍历。现在客户端只读现成的结果。
    ///
    /// args：days = 统计时段（天）。缺省 = 不限时段、柱状图仍是 7 天（老行为）；
    /// 0 = 全部时间（柱状图取最近 30 天）；7 / 30 = 近 N 天。
    /// </summary>
    private TaskStatsDTO TasksStats(IpcRequest req)
    {
        var days = ReadLongOrNull(req, "days");
        var rangeDays = (int)(days ?? 0);
        var barDays = days.HasValue ? (rangeDays == 0 ? 30 : rangeDays) : 7;
        var s = TaskStats.Build(_vm.Tasks, DateTime.Today, barDays, rangeDays: rangeDays);
        var dto = new TaskStatsDTO
        {
            DoneCount = s.DoneCount,
            OverdueCount = s.OverdueCount,
            PendingCount = s.PendingCount,
            RangeDays = s.RangeDays,
        };
        foreach (var d in s.Week)
            dto.Week.Add(new StatsDayDTO { DayKey = d.DayKey, Count = d.Count });
        foreach (var c in s.Categories)
            dto.Categories.Add(new StatsCategoryDTO { Name = c.Name, Count = c.Count });
        foreach (var p in s.Projects)
            dto.Projects.Add(new StatsProjectDTO { Name = p.Name, Count = p.Count });
        dto.Done = s.Done.Select(ToDto).ToList();
        dto.RecentDone = s.RecentDone.Select(ToDto).ToList();
        return dto;
    }

    /// <summary>
    /// 日历数据：按天聚合好的任务、圆点与横条。
    ///
    /// 规则在 Core 的 CalendarQuery 里。以前这段在 Swift 的 CalendarView
    /// 里，而且是写在 body 里的——每渲染一次就把全部任务重扫一遍，
    /// 点一下日期要等它算完才动。现在客户端按天查表即可。
    ///
    /// args：month = "yyyy-MM"。
    /// </summary>
    private CalendarDTO TasksCalendar(IpcRequest req)
    {
        var month = ReadString(req, "month") ?? "";
        var monthStart = ParseMonth(month);
        // 窗口取「月初前 6 天」到「月初后 41 天」：
        // 日历是 6 周 × 7 天的网格，起点最早落在月初前 6 天、终点最晚落在月初后 41 天，
        // 这样无论一周从哪天开始，这个窗口都盖得住整个网格。
        var result = CalendarQuery.Build(_vm.Tasks, monthStart.AddDays(-6), monthStart.AddDays(41));

        var dto = new CalendarDTO
        {
            Month = monthStart.ToString("yyyy-MM"),
            Summary = new CalendarSummaryDTO { Pending = result.Pending, Overdue = result.Overdue },
            LaneCount = result.LaneCount,
        };
        foreach (var day in result.Days)
        {
            var dd = new CalendarDayDTO { DayKey = LocalDate.DayKey(day.Date) };
            foreach (var item in day.Items)
            {
                dd.Items.Add(new CalendarItemDTO
                {
                    Task = ToDto(item.Task),
                    From = LocalDate.DayKey(item.From),
                    To = LocalDate.DayKey(item.To),
                    IsMultiDay = item.IsMultiDay,
                });
            }
            foreach (var bar in day.Bars)
            {
                dd.Bars.Add(new CalendarBarDTO
                {
                    Task = ToDto(bar.Task),
                    From = LocalDate.DayKey(bar.From),
                    To = LocalDate.DayKey(bar.To),
                    Lane = bar.Lane,
                });
            }
            dto.Days.Add(dd);
        }
        return dto;
    }

    /// <summary>
    /// 甘特图数据：时间窗里可见的任务条，按分类分组并排好序。
    ///
    /// 规则在 Core 的 GanttQuery 里，客户端只做像素排布。
    ///
    /// args：from / to = 时间窗首尾的本地自然日零点（epoch 毫秒）。
    /// </summary>
    private GanttDTO TasksGantt(IpcRequest req)
    {
        var from = ReadLongOrNull(req, "from") ?? LocalDate.DayKey(DateTime.Today);
        var to = ReadLongOrNull(req, "to") ?? from;
        var start = LocalDate.FromMs(from).Date;
        var end = LocalDate.FromMs(to).Date;
        var days = (int)(end - start).TotalDays + 1;
        if (days < 1)
            days = 1;

        var groups = GanttQuery.Build(_vm.Tasks, start, days);
        var dto = new GanttDTO();
        foreach (var g in groups)
        {
            var gd = new GanttGroupDTO { Category = g.Category };
            foreach (var r in g.Rows)
            {
                gd.Rows.Add(new GanttRowDTO
                {
                    Task = ToDto(r.Task),
                    From = r.From,
                    To = r.To,
                    IsPoint = r.IsPoint,
                });
            }
            dto.Groups.Add(gd);
        }
        return dto;
    }

    /// <summary>解析 "yyyy-MM"；不合法就退回本月。</summary>
    private static DateTime ParseMonth(string s)
    {
        if (!string.IsNullOrWhiteSpace(s)
            && DateTime.TryParseExact(s.Trim(), "yyyy-MM", System.Globalization.CultureInfo.InvariantCulture,
                                    System.Globalization.DateTimeStyles.None, out var d))
        {
            return new DateTime(d.Year, d.Month, 1);
        }
        var today = DateTime.Today;
        return new DateTime(today.Year, today.Month, 1);
    }

    private IpcResponse TasksAdd(IpcRequest req)
    {
        var dto = Read<TaskDTO>(req, "task");
        if (dto == null)
            return Fail("缺少 task 参数");

        var t = new TaskItem
        {
            Uid = string.IsNullOrEmpty(dto.Uid) ? SyncJson.NewUid() : dto.Uid,
            Title = dto.Title,
            Notes = dto.Notes,
            Category = dto.Category,
            Priority = dto.Priority,
            Project = dto.Project,
            HasDeadline = dto.HasDeadline,
            StartAt = IpcJson.FromMs(dto.StartAt),
            DueAt = IpcJson.FromMs(dto.DueAt),
            SoftDue = IpcJson.FromMs(dto.SoftDue),
            CreatedAt = DateTime.Now,
        };
        foreach (var s in dto.Subtasks)
        {
            t.Subtasks.Add(new Subtask
            {
                Uid = string.IsNullOrEmpty(s.Uid) ? SyncJson.NewUid() : s.Uid,
                Title = s.Title,
                IsDone = s.IsDone,
                DoneAt = IpcJson.FromMs(s.DoneAt),
            });
        }
        _vm.Add(t);
        AfterChange();
        return Ok(t.Id);
    }

    private IpcResponse TasksUpdate(IpcRequest req)
    {
        var dto = Read<TaskDTO>(req, "task");
        if (dto == null)
            return Fail("缺少 task 参数");

        var current = _vm.Tasks.FirstOrDefault(x => x.Id == dto.Id);
        if (current == null)
            return Fail($"任务不存在：{dto.Id}");

        var draft = current.Clone();
        draft.Title = dto.Title;
        draft.Notes = dto.Notes;
        draft.Category = dto.Category;
        draft.Priority = dto.Priority;
        draft.Project = dto.Project;
        draft.HasDeadline = dto.HasDeadline;
        draft.StartAt = IpcJson.FromMs(dto.StartAt);
        draft.DueAt = IpcJson.FromMs(dto.DueAt);
        draft.SoftDue = IpcJson.FromMs(dto.SoftDue);
        draft.Subtasks.Clear();
        foreach (var s in dto.Subtasks)
        {
            draft.Subtasks.Add(new Subtask
            {
                Id = s.Id,
                Uid = string.IsNullOrEmpty(s.Uid) ? SyncJson.NewUid() : s.Uid,
                Title = s.Title,
                IsDone = s.IsDone,
                DoneAt = IpcJson.FromMs(s.DoneAt),
            });
        }

        _vm.Update(draft);
        AfterChange();
        return Ok(true);
    }

    private IpcResponse TasksToggleDone(IpcRequest req)
    {
        var id = ReadLong(req, "id");
        var t = _vm.Tasks.FirstOrDefault(x => x.Id == id);
        if (t == null)
            return Fail($"任务不存在：{id}");
        _vm.ToggleDone(t);
        AfterChange();
        return Ok(true);
    }

    private IpcResponse TasksRemove(IpcRequest req)
    {
        var id = ReadLong(req, "id");
        var t = _vm.Tasks.FirstOrDefault(x => x.Id == id);
        if (t == null)
            return Fail($"任务不存在：{id}");
        _vm.Remove(t);
        AfterChange();
        return Ok(true);
    }

    private IpcResponse TasksToggleSubtask(IpcRequest req)
    {
        var taskId = ReadLong(req, "taskId");
        var subId = ReadLong(req, "subtaskId");
        var t = _vm.Tasks.FirstOrDefault(x => x.Id == taskId);
        if (t == null)
            return Fail($"任务不存在：{taskId}");
        var s = t.Subtasks.FirstOrDefault(x => x.Id == subId);
        if (s == null)
            return Fail($"子任务不存在：{subId}");
        _vm.ToggleSubtask(t, s);
        AfterChange();
        return Ok(true);
    }

    // MARK: - 设置

    private IpcResponse SettingsSave(IpcRequest req)
    {
        var dto = Read<SettingsDTO>(req, "settings");
        if (dto == null)
            return Fail("缺少 settings 参数");

        var s = _vm.Settings;
        s.FontScale = dto.FontScale;
        s.DarkTheme = dto.DarkTheme;
        s.ThemeMode = dto.ThemeMode;
        s.TextColorIndex = dto.TextColorIndex;
        s.LeftNavCollapsed = dto.LeftNavCollapsed;
        s.RemindEnabled = dto.RemindEnabled;
        s.SidebarOpacity = dto.SidebarOpacity;
        s.SidebarBlur = dto.SidebarBlur;
        s.SidebarRowGap = dto.SidebarRowGap;
        s.SidebarTintMode = dto.SidebarTintMode;
        s.SidebarLocked = dto.SidebarLocked;
        s.SidebarCalendarMode = dto.SidebarCalendarMode;
        _vm.SaveSettings();
        _server.Broadcast("settings.changed");
        _widget.WriteSnapshot();
        return Ok(true);
    }

    // MARK: - 自然语言录入

    private IpcResponse QuickParse(IpcRequest req)
    {
        var text = ReadString(req, "text") ?? "";
        var r = DayBar.Services.QuickParse.Parse(text);
        return Ok(new QuickParseDTO
        {
            Title = r.Title,
            HasDeadline = r.HasDeadline,
            StartAt = IpcJson.Ms(r.Start),
            DueAt = IpcJson.Ms(r.Due),
            Category = r.Category,
            Priority = r.Priority,
            Project = r.Project,
            Summary = r.Summary,
        });
    }

    // MARK: - 同步

    private SyncStatusDTO SyncStatus()
    {
        return new SyncStatusDTO
        {
            State = _sync.Status.ToString().ToLowerInvariant(),
            ServerUrl = _sync.SavedServerUrl(),
            Account = string.IsNullOrEmpty(_sync.AccountEmail) ? null : _sync.AccountEmail,
            LastSyncAt = IpcJson.Ms(_sync.LastSyncAt),
            LastError = _sync.LastError,
            PendingOps = _sync.PendingOps(),
            AuthExpired = _sync.AuthExpired,
        };
    }

    private IpcResponse SyncLogin(IpcRequest req)
    {
        var url = ReadString(req, "serverUrl") ?? "";
        var email = ReadString(req, "email") ?? "";
        var password = ReadString(req, "password") ?? "";
        var invite = ReadString(req, "inviteCode");

        AuthResult result;
        if (string.IsNullOrEmpty(invite))
            result = _sync.LoginAsync(url, email, password).GetAwaiter().GetResult();
        else
            result = _sync.RegisterAsync(url, email, password, null, invite).GetAwaiter().GetResult();

        if (!result.Success)
            return Fail(result.Error);
        AfterChange();
        return Ok(true);
    }

    private IpcResponse SyncRegister(IpcRequest req)
    {
        var url = ReadString(req, "serverUrl") ?? "";
        var email = ReadString(req, "email") ?? "";
        var password = ReadString(req, "password") ?? "";
        var name = ReadString(req, "displayName");
        var invite = ReadString(req, "inviteCode");

        var result = _sync.RegisterAsync(url, email, password, name, invite).GetAwaiter().GetResult();
        if (!result.Success)
            return Fail(result.Error);
        AfterChange();
        return Ok(true);
    }

    private IpcResponse SyncLogout()
    {
        _sync.LogoutAsync().GetAwaiter().GetResult();
        AfterChange();
        return Ok(true);
    }

    private IpcResponse SyncNow()
    {
        // 「立即同步」：循环还活着就把它叫醒；已经退出（比如取消过）就重新拉起。
        _sync.RequestNow();
        return Ok(true);
    }

    private List<ConflictDTO> ConflictList()
    {
        return _sync.ListConflicts().Select(c => new ConflictDTO
        {
            Entity = c.Entity,
            EntityId = c.EntityId,
            Reason = c.Reason,
            At = IpcJson.Ms(c.CreatedAt),
            Payload = c.LocalPayload,
        }).ToList();
    }

    // MARK: - 导出与备份

    private IpcResponse ExportIcs()
    {
        var path = Path.Combine(AgentPaths.DataDir, $"daybar-{DateTime.Now:yyyyMMdd-HHmm}.ics");
        var ics = Ics.Build(_vm.Tasks);
        File.WriteAllText(path, ics);
        return Ok(path);
    }

    private IpcResponse Backup()
    {
        var path = Path.Combine(AgentPaths.DataDir, $"backup-{DateTime.Now:yyyyMMdd-HHmmss-fff}.db");
        _store.Backup(path);
        return Ok(path);
    }

    // MARK: - 变更后的统一收尾

    /// <summary>数据变了：广播给 GUI、刷新小组件快照。</summary>
    public void AfterChange()
    {
        _server.Broadcast("tasks.changed");
        _widget.WriteSnapshot();
    }

    /// <summary>
    /// 落提醒状态（已提醒到第几档）。
    ///
    /// 走专门的轻量接口，不经过 UpdateTask：
    ///   · 提醒状态是设备本地的，不该进同步队列（否则每次提醒都推一版服务器）；
    ///   · 也不该动任务正文。
    /// </summary>
    public void SetReminderState(long id, int stage, DateTime at)
    {
        _store.UpdateReminderState(id, stage, at);
    }

    // MARK: - DTO 映射

    internal static TaskDTO ToDto(TaskItem t) => new()
    {
        Id = t.Id,
        Uid = t.Uid,
        Title = t.Title,
        Notes = t.Notes,
        Category = t.Category,
        Priority = t.Priority,
        Project = t.Project,
        HasDeadline = t.HasDeadline,
        StartAt = IpcJson.Ms(t.StartAt),
        DueAt = IpcJson.Ms(t.DueAt),
        SoftDue = IpcJson.Ms(t.SoftDue),
        IsDone = t.IsDone,
        DoneAt = IpcJson.Ms(t.DoneAt),
        CreatedAt = IpcJson.Ms(t.CreatedAt),
        Subtasks = t.Subtasks.Select(s => new SubtaskDTO
        {
            Id = s.Id,
            Uid = s.Uid,
            Title = s.Title,
            IsDone = s.IsDone,
            DoneAt = IpcJson.Ms(s.DoneAt),
        }).ToList(),
    };

    internal static ReminderEventDTO ToReminderDto(ReminderEvent ev) => new()
    {
        Task = ToDto(ev.Task),
        Stage = ev.Stage,
        Headline = ev.Headline,
        Detail = ev.Detail,
    };

    internal static SettingsDTO ToDto(AppSettings s) => new()
    {
        FontScale = s.FontScale,
        DarkTheme = s.DarkTheme,
        ThemeMode = s.ThemeMode,
        TextColorIndex = s.TextColorIndex,
        LeftNavCollapsed = s.LeftNavCollapsed,
        RemindEnabled = s.RemindEnabled,
        SidebarOpacity = s.SidebarOpacity,
        SidebarBlur = s.SidebarBlur,
        SidebarRowGap = s.SidebarRowGap,
        SidebarTintMode = s.SidebarTintMode,
        SidebarLocked = s.SidebarLocked,
        SidebarCalendarMode = s.SidebarCalendarMode,
    };

    // MARK: - 参数读取

    private static IpcResponse Ok(object? data)
    {
        var resp = new IpcResponse { Ok = true };
        if (data != null)
            resp.Data = JsonSerializer.SerializeToElement(data, IpcJson.Options);
        return resp;
    }

    private static IpcResponse Fail(string error) => new() { Ok = false, Error = error };

    private static JsonElement? Args(IpcRequest req) =>
        req.Args.HasValue && req.Args.Value.ValueKind == JsonValueKind.Object ? req.Args.Value : null;

    private static T? Read<T>(IpcRequest req, string key) where T : class
    {
        var args = Args(req);
        if (args == null || !args.Value.TryGetProperty(key, out var el))
            return null;
        if (el.ValueKind != JsonValueKind.Object)
            return null;
        return el.Deserialize<T>(IpcJson.Options);
    }

    private static string? ReadString(IpcRequest req, string key)
    {
        var args = Args(req);
        if (args == null || !args.Value.TryGetProperty(key, out var el))
            return null;
        return el.ValueKind == JsonValueKind.String ? el.GetString() : null;
    }

    private static long ReadLong(IpcRequest req, string key)
    {
        var args = Args(req);
        if (args == null || !args.Value.TryGetProperty(key, out var el))
            return 0;
        if (el.ValueKind == JsonValueKind.Number)
            return el.GetInt64();
        if (el.ValueKind == JsonValueKind.String && long.TryParse(el.GetString(), out var v))
            return v;
        return 0;
    }

    /// <summary>读整型参数；没有这个参数时返回 null（区别于「显式传 0」）。</summary>
    private static long? ReadLongOrNull(IpcRequest req, string key)
    {
        var args = Args(req);
        if (args == null || !args.Value.TryGetProperty(key, out var el))
            return null;
        if (el.ValueKind == JsonValueKind.Number)
            return el.GetInt64();
        if (el.ValueKind == JsonValueKind.String && long.TryParse(el.GetString(), out var v))
            return v;
        return null;
    }

    /// <summary>读布尔参数；缺省时用 <paramref name="fallback"/>。</summary>
    private static bool ReadBool(IpcRequest req, string key, bool fallback)
    {
        var args = Args(req);
        if (args == null || !args.Value.TryGetProperty(key, out var el))
            return fallback;
        if (el.ValueKind == JsonValueKind.True)
            return true;
        if (el.ValueKind == JsonValueKind.False)
            return false;
        if (el.ValueKind == JsonValueKind.String && bool.TryParse(el.GetString(), out var v))
            return v;
        if (el.ValueKind == JsonValueKind.Number)
            return el.GetInt64() != 0;
        return fallback;
    }
}
