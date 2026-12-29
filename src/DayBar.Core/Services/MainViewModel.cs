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
    /// <summary>唤起工作台并切到日历视图；常驻条右键菜单用。</summary>
    public Action? RevealCalendar { get; set; }
    /// <summary>打开快速录入窗；常驻条右键菜单用。</summary>
    public Action? RevealQuickAdd { get; set; }

    /// <summary>4.0 云同步服务（App 启动时注入；未登录时停在 Disabled 不产生流量）。</summary>
    public SyncService? Sync { get; set; }

    public string FilterCategory { get; set; } = "全部";

    /// <summary>按项目标签筛选；与 <see cref="FilterCategory"/> 二选一，UI 里选中一边会清掉另一边。</summary>
    public string FilterProject { get; set; } = "全部";

    public bool ShowDone { get; set; }

    /// <summary>本进程是否已经灌过示例任务：保证最多灌一次。</summary>
    private bool _seeded;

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
            // 历史数据里可能出现“起始晚于结束”，读进来先拉正并回写。
            // userInitiated:false —— 这是程序自己的回写，不代表用户碰过这条任务，
            // 也就不会把还没动过的示例任务“转正”成会同步的普通任务。
            if (t.NormalizeRange())
                Store.UpdateTask(t, userInitiated: false);
            Tasks.Add(t);
        }
        // 只有「全新库」才灌示例：用户主动把任务删光后重启，库里同样是一条不剩，
        // 那是用户的决定，不是首次启动，不该把示例任务塞回来。
        // _seeded 保证一个进程最多灌一次，Reload() 被再次调用也不会重复灌。
        if (Tasks.Count == 0 && Store.IsFreshDatabase && !_seeded)
        {
            Seed();
            _seeded = true;
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// 从数据库重新载入任务，但**不灌示例数据**。
    ///
    /// 与 Reload 的区别：Reload 只在「全新库」时灌一次示例——那是给「首次启动」用的。
    /// 但在运行期（比如同步把变更落库后刷新内存表）调用 Reload，
    /// 会把用户刚删光的任务又变成示例任务。运行期的刷新一律走这里。
    /// </summary>
    public void ReloadFromStore()
    {
        Tasks.Clear();
        foreach (var t in Store.LoadTasks())
        {
            if (t.NormalizeRange())
                Store.UpdateTask(t, userInitiated: false);
            Tasks.Add(t);
        }
        Changed?.Invoke();
    }

    private void Seed()
    {
        var today = DateTime.Today;
        var now = DateTime.Now;
        var items = new[]
        {
            new TaskItem { Title = "确认 Q4 预算表（财务复核）", Category = "工作", Priority = 0, HasDeadline = true, DueAt = today.AddHours(21), Project = "预算" },
            new TaskItem { Title = "评审会：新版本交互稿", Category = "工作", Priority = 0, HasDeadline = true, DueAt = today.AddHours(19), Project = "交互" },
            new TaskItem { Title = "回复客户合同条款", Category = "工作", Priority = 1, HasDeadline = true, DueAt = today.AddDays(1).AddHours(10), Project = "合同" },
            new TaskItem { Title = "整理本周工作小结", Category = "工作", Priority = 1, HasDeadline = false, StartAt = now },
            new TaskItem { Title = "学习 Avalonia 布局系统", Category = "学习", Priority = 1, HasDeadline = false, StartAt = now },
            new TaskItem { Title = "预约体检", Category = "生活", Priority = 2, HasDeadline = true, DueAt = today.AddDays(2).AddHours(9) },
            new TaskItem { Title = "采购办公用品", Category = "生活", Priority = 2, HasDeadline = false, StartAt = now },
        };
        foreach (var t in items)
        {
            // sample:true —— 示例任务不入 outbox、登录后也不会被推上云端；
            // 用户亲手改了哪条，哪条才转正（见 Store.UpdateTask）。
            Store.InsertTask(t, sample: true);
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

    /// <summary>云同步拉取落地后由 App 调度到 UI 线程：重读设置与任务并刷新界面。
    /// 必须用 ReloadFromStore：用户把任务删空并同步后库为空，若走 Reload() 会重新灌示例任务，
    /// 示例任务随后又被引导上传到服务器（删空操作被复活）。</summary>
    public void SyncReload()
    {
        Settings.Load(Store);
        Settings.Apply();
        ReloadFromStore();
        NotifySettings();
    }

    public IEnumerable<TaskItem> AllTasks => Tasks;

    public IEnumerable<TaskItem> Pending => Tasks.Where(t => !t.IsDone);

    public IEnumerable<TaskItem> Overdue => Pending.Where(t => t.IsOverdue);

    public IEnumerable<TaskItem> Today => Pending.Where(t =>
        !t.IsOverdue && t.HasDeadline && t.DueAt.HasValue && t.DueAt.Value.Date == DateTime.Today);

    public IEnumerable<TaskItem> ThisWeek => Pending.Where(t =>
        t.HasDeadline && t.DueAt.HasValue && t.DueAt.Value.Date > DateTime.Today && t.DueAt.Value.Date <= DateTime.Today.AddDays(7));

    /// <summary>
    /// 以后到期：有结束时间、且在 7 天之后（或压根没填结束时间）。
    /// 常驻条的兜底组：没有它，这些未完成的任务在常驻条里就一个都看不到了。
    /// </summary>
    public IEnumerable<TaskItem> Later => Pending.Where(t =>
        t.HasDeadline && (!t.DueAt.HasValue || t.DueAt.Value.Date > DateTime.Today.AddDays(7)))
        .OrderBy(t => t.DueAt);

    /// <summary>待安排：仅起始（无截止）的任务，按起始时间排。</summary>
    public IEnumerable<TaskItem> Recent => Pending.Where(t => !t.HasDeadline).OrderBy(t => t.StartAt ?? t.CreatedAt);

    /// <summary>已完成：最近完成的排最前（没有完成时刻的老数据退回按创建时间）。</summary>
    public IEnumerable<TaskItem> Done => Tasks.Where(t => t.IsDone)
        .OrderByDescending(t => t.DoneAt ?? t.CreatedAt);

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

    public int CountDoneOn(DateTime d) =>
        Tasks.Count(t => t.IsDone && t.DoneAt.HasValue && t.DoneAt.Value.Date == d.Date);
}
