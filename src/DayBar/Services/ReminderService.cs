using System;
using System.Linq;
using Avalonia.Threading;
using DayBar.Views;

namespace DayBar.Services;

/// <summary>
/// M5 提醒服务：每 20 秒扫一眼，到期任务（未完成、有截止时间、误差 10 分钟内）弹提醒卡。
/// 同一任务只提醒一次（RemindedAt 去重）；「10 分钟后再提醒」把截止时间后推。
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

    private void Tick()
    {
        if (_toast != null) return;
        if (!_vm.Settings.RemindEnabled) return;
        var now = DateTime.Now;
        var due = _vm.Tasks
            .Where(t => !t.IsDone && t.HasDeadline && t.DueAt.HasValue)
            .Where(t => t.DueAt!.Value <= now.AddSeconds(5) && now - t.DueAt.Value <= TimeSpan.FromMinutes(10))
            .Where(t => t.RemindedAt == null || t.RemindedAt < t.DueAt)
            .OrderBy(t => t.DueAt)
            .FirstOrDefault();
        if (due == null) return;
        Show(due);
    }

    private void Show(Models.TaskItem task)
    {
        task.RemindedAt = DateTime.Now;
        _vm.Update(task);

        _toast = new ReminderToast(
            task,
            onDone: () => { task.IsDone = true; _vm.Update(task); },
            onSnooze: () =>
            {
                task.DueAt = DateTime.Now.AddMinutes(10);
                task.RemindedAt = null;
                _vm.Update(task);
            });
        _toast.Closed += (_, _) => _toast = null;
        try { _toast.Show(); }
        catch (Exception ex) { Log.Err("Reminder", ex); _toast = null; }
    }

    public void Dispose() => _timer.Stop();
}
