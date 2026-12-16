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
///
/// 规则（2026-12 用户口径）：
///   · 无结束时间：到期前 15 分钟提醒一次；
///   · 有结束时间：提前 1 天 / 1 小时 / 15 分钟 / 到期时各提醒一次；
///   · 过期仍未完成：到期之后再每小时提醒一次，共 5 次。
///
/// 「到第几档了」记在 TaskItem.RemindedStage 上（设备本地状态，不进同步）。
/// </summary>
public static class TaskReminder
{
    /// <summary>提前 1 天。</summary>
    public const int StageDayBefore = 1;
    /// <summary>提前 1 小时。</summary>
    public const int StageHourBefore = 2;
    /// <summary>提前 15 分钟。</summary>
    public const int StageQuarterBefore = 3;
    /// <summary>到期时刻。</summary>
    public const int StageDue = 4;
    /// <summary>逾期第 1 小时（到期后每小时一次的第一档）。</summary>
    public const int StageOverdueFirst = 5;
    /// <summary>逾期第 5 小时（最后一档，之后不再提醒）。</summary>
    public const int StageOverdueLast = 9;

    /// <summary>逾期后一共再提醒几次（每小时一次）。</summary>
    public const int OverdueRepeats = 5;

    /// <summary>
    /// 一个提醒档位的时间点。
    /// </summary>
    /// <param name="Stage">档位编号。</param>
    /// <param name="TriggerAt">到这一刻就该提醒了。</param>
    private readonly record struct Point(int Stage, DateTime TriggerAt);

    /// <summary>
    /// 找出当前该提醒的任务（返回全部）。
    ///
    /// 一个任务最多产出一条事件：取「当前档位」——即触发时刻已过、且还没提醒过的那一档。
    /// </summary>
    public static List<ReminderEvent> FindAllDue(IEnumerable<TaskItem> tasks, DateTime now)
    {
        var list = new List<ReminderEvent>();
        if (tasks == null)
            return list;
        foreach (var t in tasks)
        {
            if (t == null || t.IsDone)
                continue;
            var ev = Evaluate(t, now);
            if (ev != null)
                list.Add(ev);
        }
        return list
            .OrderByDescending(e => e.Stage)
            .ThenBy(e => e.Task.DueAt ?? e.Task.SoftDue ?? e.Task.StartAt ?? DateTime.MaxValue)
            .ToList();
    }

    /// <summary>找出当前最该提醒的一条（Windows 端一次只弹一张卡片）。</summary>
    public static ReminderEvent? FindDue(IEnumerable<TaskItem> tasks, DateTime now)
        => FindAllDue(tasks, now).FirstOrDefault();

    /// <summary>判定单个任务当前该弹哪一档；不该提醒时返回 null。</summary>
    private static ReminderEvent? Evaluate(TaskItem t, DateTime now)
    {
        Point? candidate = null;
        foreach (var p in PointsFor(t))
        {
            if (now < p.TriggerAt)
                break;              // 触发时刻按升序排列，后面的只会更晚
            if (p.Stage <= t.RemindedStage)
                continue;  // 这一档已经提醒过了
            // 提醒是「任务存在的时候」才有意义：任务建好时这一档已经过去的，
            // 别再拿它开刀（比如刚建的任务不该收到「提前一天到期」）。
            if (p.Stage <= StageQuarterBefore && t.CreatedAt > p.TriggerAt)
                continue;
            candidate = p;
        }
        if (candidate == null)
            return null;

        // 错过太久就不补发了。
        //
        // 补发窗口没有上限的话，agent 每次重启（装更新、重启机器）都会把
        // 所有早就逾期的任务一次性弹一遍——用户看到的是「一开机就是十条通知」。
        // 窗口内（比如设备睡了一小时）再补一条是合理的，超过就算了。
        if (now - candidate.Value.TriggerAt > GraceFor(candidate.Value.Stage))
            return null;

        return Build(t, candidate.Value, now);
    }

    /// <summary>这一档过了多久还算「补发得及时」。</summary>
    private static TimeSpan GraceFor(int stage) => stage switch
    {
        StageDayBefore => TimeSpan.FromHours(12),
        StageHourBefore => TimeSpan.FromMinutes(45),
        StageQuarterBefore => TimeSpan.FromMinutes(20),
        StageDue => TimeSpan.FromMinutes(30),
        _ => TimeSpan.FromMinutes(30),
    };

    /// <summary>该任务的全部提醒档位（按触发时刻升序）。</summary>
    private static List<Point> PointsFor(TaskItem t)
    {
        var points = new List<Point>();
        if (t.HasDeadline && t.DueAt.HasValue)
        {
            var due = t.DueAt.Value;
            points.Add(new Point(StageDayBefore, due.AddDays(-1)));
            points.Add(new Point(StageHourBefore, due.AddHours(-1)));
            points.Add(new Point(StageQuarterBefore, due.AddMinutes(-15)));
            points.Add(new Point(StageDue, due));
            for (int i = 1; i <= OverdueRepeats; i++)
                points.Add(new Point(StageOverdueFirst + i - 1, due.AddHours(i)));
        }
        else
        {
            // 无结束时间：参考点取软期限，其次起始时间；两个都没有就没有提醒。
            // 注意新任务的 StartAt 默认等于创建时刻，所以「提前 15 分钟」那一档
            // 会被 CreatedAt 挡掉——刚建的任务不会莫名其妙弹提醒。
            var reference = t.SoftDue ?? t.StartAt;
            if (!reference.HasValue)
                return points;
            points.Add(new Point(StageQuarterBefore, reference.Value.AddMinutes(-15)));
        }
        return points;
    }

    private static ReminderEvent Build(TaskItem t, Point p, DateTime now)
    {
        var (headline, detail) = Describe(t, p, now);
        return new ReminderEvent
        {
            Task = t,
            Stage = p.Stage,
            Headline = headline,
            Detail = detail,
        };
    }

    private static (string headline, string detail) Describe(TaskItem t, Point p, DateTime now)
    {
        var reference = t.HasDeadline && t.DueAt.HasValue ? t.DueAt.Value : (t.SoftDue ?? t.StartAt);
        var stamp = reference?.ToString("M月d日 HH:mm") ?? "";

        switch (p.Stage)
        {
            case StageDayBefore:
                return ("明天到期", stamp);
            case StageHourBefore:
                return ("还有 1 小时到期", stamp);
            case StageQuarterBefore:
                return ("还有 15 分钟到期", stamp);
            case StageDue:
                return ("已到期", stamp);
            default:
                var due = t.DueAt!.Value;
                var hours = (int)Math.Ceiling((now - due).TotalHours);
                if (hours < 1)
                    hours = 1;
                return ($"已逾期 {hours} 小时", stamp);
        }
    }
}
