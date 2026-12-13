using System;
using System.Collections.Generic;
using System.Linq;
using DayBar.Models;

namespace DayBar.Services;

/// <summary>
/// 到期提醒的判定逻辑（纯逻辑，无 UI 依赖）。
///
/// 抽到这里是因为两处都要用：
///   · Windows 端的 ReminderService（弹自绘 toast 窗）；
///   · macOS 端的 daybar-agent（无 UI，靠 socket 把提醒事件推给主程序弹原生通知）。
/// 判定规则必须两边一致，所以只保留一份实现。
/// </summary>
public static class TaskReminder
{
    /// <summary>忽略后多久再提醒一次。</summary>
    public static readonly TimeSpan RepeatAfter = TimeSpan.FromMinutes(2);

    /// <summary>
    /// 找出当前该提醒的任务：
    /// 未完成 + 有结束时间 + 已到期（允许 5 秒误差）+ 距提醒时刻不超过 10 分钟 + 未在重复窗口内提醒过。
    /// </summary>
    public static TaskItem? FindDue(IEnumerable<TaskItem> tasks, DateTime now)
    {
        return tasks
            .Where(t => !t.IsDone && t.HasDeadline && t.DueAt.HasValue)
            .Where(t => t.DueAt!.Value <= now.AddSeconds(5) && now - t.DueAt.Value <= TimeSpan.FromMinutes(10))
            .Where(t => t.RemindedAt == null || now - t.RemindedAt.Value >= RepeatAfter)
            .OrderBy(t => t.DueAt)
            .FirstOrDefault();
    }
}
