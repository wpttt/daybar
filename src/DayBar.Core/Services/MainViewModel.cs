using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using DayBar.Models;

namespace DayBar.Services;

public class MainViewModel
{
    public Store Store { get; }
    public AppSettings Settings { get; }
    public ObservableCollection<TaskItem> Tasks { get; } = new();

    public event Action? Changed;
    public event Action? SettingsChanged;

    /// <summary>由 App 注入：退出程序 / 唤起工作台（可指定视图）。</summary>
    public Action? Quit { get; set; }
    public Action? RevealMain { get; set; }
    /// <summary>唤起工作台并切到设置页；常驻条右键菜单用，避免依赖 MainWindow 实例。</summary>
    public Action? RevealSettings { get; set; }

    /// <summary>4.0 云同步服务（App 启动时注入；未登录时停在 Disabled 不产生流量）。</summary>
    public SyncService? Sync { get; set; }

    public string FilterCategory { get; set; } = "全部";
    public bool ShowDone { get; set; }

    /// <param name="themeApplier">
    /// 主题落地回调，由 UI 层注入（把设置套到调色板）。Core 不依赖 Avalonia，
    /// 无 UI 的宿主（daybar-agent）传 null 即可。
    /// </param>
    public MainViewModel(Store store, Action<AppSettings>? themeApplier = null)
    {
        Store = store;
        Settings = new AppSettings { ThemeApplier = themeApplier };
        Settings.Load(store);
        Settings.Apply();
        Reload();
    }

    public void Reload()
    {
        Tasks.Clear();
        foreach (var t in Store.LoadTasks())
        {
            // 历史数据里可能出现“起始晚于结束”，读进来先拉正并回写
            if (t.NormalizeRange())
                Store.UpdateTask(t);
            Tasks.Add(t);
        }
        if (Tasks.Count == 0)
            Seed();
        Changed?.Invoke();
    }

    /// <summary>
    /// 从数据库重新载入任务，但**不灌示例数据**。
    ///
    /// 与 Reload 的区别：Reload 在库为空时会 Seed()——那是给「首次启动」用的。
    /// 但在运行期（比如同步把变更落库后刷新内存表）调用 Reload，
    /// 会把用户刚删光的任务又变成示例任务。运行期的刷新一律走这里。
    /// </summary>
    public void ReloadFromStore()
    {
        Tasks.Clear();
        foreach (var t in Store.LoadTasks())
        {
            if (t.NormalizeRange())
                Store.UpdateTask(t);
            Tasks.Add(t);
        }
        Changed?.Invoke();
    }

    private void Seed()
    {
        var today = DateTime.Today;
        var items = new[]
        {
            new TaskItem { Title = "确认 Q4 预算表（财务复核）", Category = "工作", Priority = 0, HasDeadline = true, DueAt = today.AddHours(21), Project = "预算" },
            new TaskItem { Title = "评审会：新版本交互稿", Category = "工作", Priority = 0, HasDeadline = true, DueAt = today.AddHours(19), Project = "交互" },
            new TaskItem { Title = "回复客户合同条款", Category = "工作", Priority = 1, HasDeadline = true, DueAt = today.AddDays(1).AddHours(10), Project = "合同" },
            new TaskItem { Title = "整理本周工作小结", Category = "工作", Priority = 1, HasDeadline = false, SoftDue = today.AddDays(3) },
            new TaskItem { Title = "学习 Avalonia 布局系统", Category = "学习", Priority = 1, HasDeadline = false },
            new TaskItem { Title = "预约体检", Category = "生活", Priority = 2, HasDeadline = true, DueAt = today.AddDays(2).AddHours(9) },
            new TaskItem { Title = "采购办公用品", Category = "生活", Priority = 2, HasDeadline = false },
        };
        foreach (var t in items)
        {
            Store.InsertTask(t);
            Tasks.Add(t);
        }
    }

    public void Add(TaskItem t)
    {
        Store.InsertTask(t);
        Tasks.Add(t);
        Changed?.Invoke();
        Sync?.RequestSoon();
    }

    public void Update(TaskItem t)
    {
        Store.UpdateTask(t);

        // 编辑器传入的是草稿；仅在数据库提交成功后替换列表中的共享对象。
        var index = Tasks.IndexOf(t);
        if (index < 0)
        {
            for (var i = 0; i < Tasks.Count; i++)
            {
                if (Tasks[i].Id == t.Id)
                { index = i; break; }
            }
        }
        if (index >= 0 && !ReferenceEquals(Tasks[index], t))
            Tasks[index] = t;
        Changed?.Invoke();
        Sync?.RequestSoon();
    }

    public void ToggleDone(TaskItem t)
    {
        // Store 在数据库提交成功后才同步修改内存状态。
        Store.SetDone(t, !t.IsDone);
        Changed?.Invoke();
        Sync?.RequestSoon();
    }

    public void Remove(TaskItem t)
    {
        Store.DeleteTask(t.Id);
        Tasks.Remove(t);
        Changed?.Invoke();
        Sync?.RequestSoon();
    }

    public void NotifySettings() => SettingsChanged?.Invoke();

    /// <summary>
    /// 设置页拖动滑块的「实时预览」：只让常驻条跟着变，不触发工作台重建
    /// （工作台重建会把正在拖的滑块从视觉树上摘掉，滑块就只响应第一下）。
    /// </summary>
    public event Action? SettingsPreview;

    public void PreviewSettings()
    {
        Settings.Apply();
        SettingsPreview?.Invoke();
    }

    public void SaveSettings()
    {
        Settings.Apply();
        Settings.Save(Store);
        SettingsChanged?.Invoke();
        Changed?.Invoke();
        // 账号级设置键在 Store 落库时已登记 outbox，这里请求尽快同步。
        Sync?.RequestSoon();
    }

    /// <summary>云同步拉取落地后由 App 调度到 UI 线程：重读设置与任务并刷新界面。</summary>
    public void SyncReload()
    {
        Settings.Load(Store);
        Settings.Apply();
        Reload();
        NotifySettings();
    }

    public IEnumerable<TaskItem> AllTasks => Tasks;

    public IEnumerable<TaskItem> Pending => Tasks.Where(t => !t.IsDone);

    public IEnumerable<TaskItem> Overdue => Pending.Where(t => t.IsOverdue);

    public IEnumerable<TaskItem> Today => Pending.Where(t =>
        !t.IsOverdue && t.HasDeadline && t.DueAt.HasValue && t.DueAt.Value.Date == DateTime.Today);

    public IEnumerable<TaskItem> ThisWeek => Pending.Where(t =>
        (t.HasDeadline && t.DueAt.HasValue && t.DueAt.Value.Date > DateTime.Today && t.DueAt.Value.Date <= DateTime.Today.AddDays(7))
        || (!t.HasDeadline && t.SoftDue.HasValue && t.SoftDue.Value.Date <= DateTime.Today.AddDays(7)));

    /// <summary>
    /// 以后到期：有结束时间、且在 7 天之后（或压根没填结束时间）。
    /// 常驻条的兜底组：没有它，这些未完成的任务在常驻条里就一个都看不到了。
    /// </summary>
    public IEnumerable<TaskItem> Later => Pending.Where(t =>
        t.HasDeadline && (!t.DueAt.HasValue || t.DueAt.Value.Date > DateTime.Today.AddDays(7)))
        .OrderBy(t => t.DueAt);

    public IEnumerable<TaskItem> Recent => Pending.Where(t => !t.HasDeadline && !(t.SoftDue.HasValue && t.SoftDue.Value.Date <= DateTime.Today.AddDays(7))).OrderBy(t => t.SoftDue);

    /// <summary>已完成：最近完成的排最前（没有完成时刻的老数据退回按创建时间）。</summary>
    public IEnumerable<TaskItem> Done => Tasks.Where(t => t.IsDone)
        .OrderByDescending(t => t.DoneAt ?? t.CreatedAt);

    /// <summary>某天被任务覆盖（跨天任务在它经过的每一天都出现）。含已完成，日历上要留痕。</summary>
    public IEnumerable<TaskItem> ForDate(DateTime date)
    {
        var d = date.Date;
        return Tasks.Where(t =>
            t.SpanFrom.HasValue && t.SpanTo.HasValue
            && t.SpanFrom.Value.Date <= d && d <= t.SpanTo.Value.Date);
    }

    /// <summary>勾选/取消子任务并落库（子任务表每次整体重写，直接走 UpdateTask）。</summary>
    public void ToggleSubtask(TaskItem t, Subtask s)
    {
        var draft = t.Clone();
        var subtask = draft.Subtasks.FirstOrDefault(x => x.Id == s.Id);
        if (subtask == null)
            throw new InvalidOperationException("子任务不存在，请刷新后重试。");
        subtask.IsDone = !subtask.IsDone;
        subtask.DoneAt = subtask.IsDone ? DateTime.Now : null;
        Update(draft);
    }

    public IEnumerable<TaskItem> InRange(DateTime start, int days)
    {
        for (int i = 0; i < days; i++)
            foreach (var t in ForDate(start.AddDays(i)))
                yield return t;
    }

    public int CountDoneOn(DateTime d) =>
        Tasks.Count(t => t.IsDone && t.DoneAt.HasValue && t.DoneAt.Value.Date == d.Date);

    public IEnumerable<TaskItem> Filtered
    {
        get
        {
            var q = FilterCategory == "全部" ? Tasks : Tasks.Where(t => t.Category == FilterCategory);
            if (!ShowDone)
                q = q.Where(t => !t.IsDone);
            return q.OrderBy(t => t.IsDone).ThenBy(t => t.Priority).ThenBy(t => t.HasDeadline ? 1 : 0).ThenBy(t => t.DueAt);
        }
    }
}
