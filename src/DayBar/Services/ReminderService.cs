using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Threading;
using DayBar.Models;
using DayBar.Services;
using DayBar.Views;

namespace DayBar.Services;

/// <summary>
/// 到期提醒：显示失败不落提醒状态。
///
/// 规则在 DayBar.Core（macOS 端 agent 共用同一份实现）：
/// 无结束时间提前 15 分钟提醒一次；有结束时间则提前 1 天 / 1 小时 / 15 分钟 /
/// 到期各提醒一次，过期仍未完成再每小时提醒一次、共 5 次。
/// 「已经提醒到第几档」记在 TaskItem.RemindedStage 上，是设备本地的状态。
/// </summary>
public sealed class ReminderService : IDisposable
{
    private readonly MainViewModel _vm;
    private readonly DispatcherTimer _timer;
    private ReminderToast? _toast;

    public ReminderService(MainViewModel vm)
    {
        _vm = vm;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    /// <summary>判定逻辑在 DayBar.Core（macOS 端 agent 共用同一份实现）。</summary>
    internal static ReminderEvent? FindDue(IEnumerable<TaskItem> tasks, DateTime now)
        => TaskReminder.FindDue(tasks, now);

    private void Tick()
    {
        if (_toast != null || !_vm.Settings.RemindEnabled)
            return;
        var due = FindDue(_vm.Tasks, DateTime.Now);
        if (due != null)
            Show(due);
    }

    private void Show(ReminderEvent ev)
    {
        var task = ev.Task;
        var toast = new ReminderToast(
            task,
            ev.Headline,
            onDone: () => Complete(task),
            onSnooze: () => Snooze(task));
        _toast = toast;
        toast.Closed += (_, _) =>
        {
            if (ReferenceEquals(_toast, toast))
                _toast = null;
        };

        try
        {
            // Show 成功只是 UI 条件；数据库也提交成功后，该次提醒才算完成。
            toast.Show();
            var at = DateTime.Now;
            task.RemindedStage = ev.Stage;
            task.RemindedAt = at;
            // 只写提醒状态，不走 vm.Update：提醒是设备本地的事，
            // 不该顺手给服务器推一版（一个任务能凭空多出 6 个版本变动）。
            _vm.Store.UpdateReminderState(task.Id, ev.Stage, at);
        }
        catch (Exception ex)
        {
            try
            { toast.Close(); }
            catch (Exception closeError) { Log.Err("ReminderClose", closeError); }
            _toast = null;
            Log.Err("Reminder", ex);
        }
    }

    private void Complete(TaskItem original)
    {
        var task = Current(original).Clone();
        task.IsDone = true;
        task.DoneAt = DateTime.Now;
        _vm.Update(task);
    }

    private void Snooze(TaskItem original)
    {
        var task = Current(original).Clone();
        task.HasDeadline = true;
        task.DueAt = DateTime.Now.AddMinutes(10);
        task.RemindedAt = null;
        task.RemindedStage = 0;
        _vm.Update(task);
    }

    private TaskItem Current(TaskItem original) =>
        _vm.Tasks.FirstOrDefault(t => t.Id == original.Id) ?? original;

    public void Dispose()
    {
        _timer.Stop();
        _toast?.Close();
        _toast = null;
    }
}
