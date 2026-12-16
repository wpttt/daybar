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
    /// <summary>「10 分钟后再提醒」压住本机提醒的时长。</summary>
    private static readonly TimeSpan SnoozeFor = TimeSpan.FromMinutes(10);

    private readonly MainViewModel _vm;
    private readonly Action<TaskItem>? _onOpen;
    private readonly DispatcherTimer _timer;

    /// <summary>被「稍后提醒」压住的任务（设备本地、只在内存里，不改任务本身）。</summary>
    private readonly Dictionary<long, Snoozed> _snoozed = new();

    private ReminderToast? _toast;

    public ReminderService(MainViewModel vm, Action<TaskItem>? onOpen = null)
    {
        _vm = vm;
        _onOpen = onOpen;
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
        var now = DateTime.Now;

        // 「10 分钟后再提醒」到点：补弹一次。
        // 只在任务没被改过（档位仍是当初那一档）时补弹；用户改了时间或已完成，就按正常档位走。
        foreach (var kv in _snoozed.Where(kv => kv.Value.Until <= now).OrderBy(kv => kv.Value.Until).ToList())
        {
            _snoozed.Remove(kv.Key);
            var task = _vm.Tasks.FirstOrDefault(t => t.Id == kv.Key);
            if (task == null || task.IsDone || task.RemindedStage != kv.Value.Stage)
                continue;
            var reference = task.HasDeadline && task.DueAt.HasValue ? task.DueAt : (task.SoftDue ?? task.StartAt);
            Show(new ReminderEvent
            {
                Task = task,
                Stage = kv.Value.Stage,
                Headline = "稍后提醒",
                Detail = reference?.ToString("M月d日 HH:mm") ?? "",
            });
            return;
        }

        var due = FindDue(_vm.Tasks.Where(t => !IsSnoozed(t, now)), now);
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
            onSnooze: () => Snooze(ev),
            onOpen: _onOpen == null ? null : () => _onOpen(Current(task)));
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
            // 先落库、后改内存：写库失败时内存不能领先于数据库，
            // 否则本次会话不再提醒，重启后又整批重弹。
            // 只写提醒状态，不走 vm.Update：提醒是设备本地的事，
            // 不该顺手给服务器推一版（一个任务能凭空多出 6 个版本变动）。
            _vm.Store.UpdateReminderState(task.Id, ev.Stage, at);
            task.RemindedStage = ev.Stage;
            task.RemindedAt = at;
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
        _snoozed.Remove(task.Id);
        _vm.Update(task);
    }

    private void Snooze(ReminderEvent ev)
    {
        var task = Current(ev.Task);

        // 「稍后提醒」是设备本地行为：只压住本机 10 分钟，绝不改任务的截止时间。
        // 旧实现把 due 改成 now+10min、档位清零并走 vm.Update：
        //   · 会把用户的截止时间改掉并推给服务器；
        //   · 「提前 15 分钟」那一档的触发点已经过去，下一个 tick 立刻又弹一次。
        // 状态只放内存：重启后按正常档位继续（已经提醒过的档位不会重弹）。
        _snoozed[task.Id] = new Snoozed(DateTime.Now.Add(SnoozeFor), ev.Stage);
    }

    private bool IsSnoozed(TaskItem t, DateTime now)
        => _snoozed.TryGetValue(t.Id, out var s) && now < s.Until;

    private TaskItem Current(TaskItem original) =>
        _vm.Tasks.FirstOrDefault(t => t.Id == original.Id) ?? original;

    public void Dispose()
    {
        _timer.Stop();
        _toast?.Close();
        _toast = null;
        _snoozed.Clear();
    }

    private sealed record Snoozed(DateTime Until, int Stage);
}
