using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Threading;
using DayBar.Models;
using DayBar.Views;

namespace DayBar.Services;

/// <summary>到期提醒：显示失败不落提醒状态；忽略后每个任务最多每两分钟再提醒一次。</summary>
public sealed class ReminderService : IDisposable
{
    internal static readonly TimeSpan RepeatAfter = TimeSpan.FromMinutes(2);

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

    internal static TaskItem? FindDue(IEnumerable<TaskItem> tasks, DateTime now)
    {
        return tasks
            .Where(t => !t.IsDone && t.HasDeadline && t.DueAt.HasValue)
            .Where(t => t.DueAt!.Value <= now.AddSeconds(5) && now - t.DueAt.Value <= TimeSpan.FromMinutes(10))
            .Where(t => t.RemindedAt == null || now - t.RemindedAt.Value >= RepeatAfter)
            .OrderBy(t => t.DueAt)
            .FirstOrDefault();
    }

    private void Tick()
    {
        if (_toast != null || !_vm.Settings.RemindEnabled)
            return;
        var due = FindDue(_vm.Tasks, DateTime.Now);
        if (due != null)
            Show(due);
    }

    private void Show(TaskItem task)
    {
        var toast = new ReminderToast(
            task,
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
            var draft = task.Clone();
            draft.RemindedAt = DateTime.Now;
            _vm.Update(draft);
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
