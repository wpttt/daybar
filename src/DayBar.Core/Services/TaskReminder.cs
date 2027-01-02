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
/// 规则（2027-01 用户口径，0.2.0）：
///   · 仅起始（无截止）：从创建日起每天 09:00 提醒一次直到完成；
///     创建时刻晚于当天 09:00 则从次日 09:00 开始。
///   · 有截止：提前 1 天 / 1 小时 / 15 分钟 / 到期时各提醒一次；
///   · 逾期后仍未完成：每天 06:00–21:00 之间每 3 小时提醒一次（06 / 09 / 12 / 15 / 18 / 21 点），
///     **一直提醒到任务完成**（旧规则是「到期后每小时一次、共 5 次」就停）。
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

    /// <summary>仅起始任务的每日提醒档位起点（100 + 距首次提醒日的天数）。</summary>
    public const int StageDailyBase = 100;

    /// <summary>
    /// 逾期提醒档位起点：<c>1000 + 距到期日的天数 × 6 + 当天第几个槽位</c>。
    ///
    /// 逾期提醒是**持续**的（每天 6 个槽位直到任务完成），档位必须随时间单调递增，
    /// 这样「已经提醒到第几档」才比得出先后。必须大于 <see cref="StageDailyBase"/>，
    /// 两类档位才不会撞号。
    /// </summary>
    public const int StageOverdueBase = 1000;

    /// <summary>逾期提醒每天从几点开始（06:00）。</summary>
    public const int OverdueFirstHour = 6;
    /// <summary>逾期提醒每隔几小时一次（3 小时）。</summary>
    public const int OverdueStepHours = 3;
    /// <summary>逾期提醒每天最后一个钟点（21:00）：06 + 3 × 5。</summary>
    public const int OverdueLastHour = OverdueFirstHour + OverdueStepHours * (OverdueSlotsPerDay - 1);
    /// <summary>逾期提醒每天几个槽位（06 / 09 / 12 / 15 / 18 / 21）。</summary>
    public const int OverdueSlotsPerDay = 6;

    /// <summary>
    /// 逾期档位的补发窗口 = 一个提醒间隔。
    ///
    /// 比一个间隔短，设备睡一小时醒来才补得上；等于一个间隔，保证同一时刻最多补一条，
    /// 也保证 21:00 那条不会拖到次日 06:00 跟新的一条挤在一起。
    /// </summary>
    public static readonly TimeSpan OverdueInterval = TimeSpan.FromHours(OverdueStepHours);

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
            .ThenBy(e => e.Task.DueAt ?? e.Task.StartAt ?? DateTime.MaxValue)
            .ToList();
    }

    /// <summary>找出当前最该提醒的一条（Windows 端一次只弹一张卡片）。</summary>
    public static ReminderEvent? FindDue(IEnumerable<TaskItem> tasks, DateTime now)
        => FindAllDue(tasks, now).FirstOrDefault();

    /// <summary>判定单个任务当前该弹哪一档；不该提醒时返回 null。</summary>
    private static ReminderEvent? Evaluate(TaskItem t, DateTime now)
    {
        Point? candidate = null;
        foreach (var p in PointsFor(t, now))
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

        // 逾期档位是持续的（每天 6 个槽位直到完成），不能像前四档那样一次枚举完，
        // 只算「此刻该弹的那一档」——不晚于 now 的最后一个槽位。
        // 它比前四档都晚，所以算出来就直接盖掉前面的候选。
        if (TryLatestOverdueSlot(t, now, out var overdue) && overdue.Stage > t.RemindedStage)
            candidate = overdue;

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
        // 逾期档位必须排在每日档位前面判断：两者都 >= 100。
        _ when stage >= StageOverdueBase => OverdueInterval,
        _ when stage >= StageDailyBase => TimeSpan.FromHours(15),   // 09:00 到当日结束
        _ => TimeSpan.FromMinutes(30),
    };

    /// <summary>该任务的前置提醒档位（按触发时刻升序）。</summary>
    private static List<Point> PointsFor(TaskItem t, DateTime now)
    {
        var points = new List<Point>();
        if (t.HasDeadline && t.DueAt.HasValue)
        {
            var due = t.DueAt.Value;
            points.Add(new Point(StageDayBefore, due.AddDays(-1)));
            points.Add(new Point(StageHourBefore, due.AddHours(-1)));
            points.Add(new Point(StageQuarterBefore, due.AddMinutes(-15)));
            points.Add(new Point(StageDue, due));
            // 逾期档位不在这里枚举（持续无限），见 TryLatestOverdueSlot。
        }
        else if (!t.HasDeadline)
        {
            // 仅起始：从创建日（创建于当日 09:00 之后则从次日起）每天 09:00 提醒。
            // 只给「今天」这一档：错过整天不补发，档位 100 + 距首次提醒日的天数，保证单调递增。
            // 没有创建时间（未初始化的内存对象 / 极旧数据）就不提醒，避免按公元 1 年逐日计算。
            if (t.CreatedAt == default)
                return points;
            var nine = t.CreatedAt.Date.AddHours(9);
            var firstDay = t.CreatedAt <= nine ? t.CreatedAt.Date : t.CreatedAt.Date.AddDays(1);
            var today = now.Date;
            if (today < firstDay)
                return points;
            var trigger = today.AddHours(9);
            if (now < trigger)
                return points;
            var stage = StageDailyBase + (int)(today - firstDay).TotalDays;
            points.Add(new Point(stage, trigger));
        }
        return points;
    }

    /// <summary>
    /// 此刻该弹的逾期档位：不晚于 <paramref name="now"/>、且**严格晚于到期时刻**的最后一个槽位。
    ///
    /// 槽位是每天 <see cref="OverdueFirstHour"/> 点起每 <see cref="OverdueStepHours"/> 小时一个。
    /// 最多只看 now 所在日与前一日：一天 6 个槽位里最早 06:00、最晚 21:00，
    /// now 最极端是 00:00，那一刻「最后一个不晚于 now 的槽位」必然落在前一天 21:00。
    /// </summary>
    private static bool TryLatestOverdueSlot(TaskItem t, DateTime now, out Point slot)
    {
        slot = default;
        if (!t.HasDeadline || !t.DueAt.HasValue)
            return false;
        var due = t.DueAt.Value;
        if (now <= due)
            return false;

        for (int back = 0; back <= 1; back++)
        {
            var day = now.Date.AddDays(-back);
            for (int s = OverdueSlotsPerDay - 1; s >= 0; s--)
            {
                var at = day.AddHours(OverdueFirstHour + s * OverdueStepHours);
                // 必须严格晚于到期：等于到期那一刻是「到期」那一档，不算逾期。
                if (at > now || at <= due)
                    continue;
                slot = new Point(
                    StageOverdueBase + (day - due.Date).Days * OverdueSlotsPerDay + s,
                    at);
                return true;
            }
        }
        return false;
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
        if (p.Stage >= StageOverdueBase)
        {
            var due = t.DueAt!.Value;
            var elapsed = now - due;
            var stamp = due.ToString("M月d日 HH:mm");
            if (elapsed.TotalHours < 24)
            {
                var hours = (int)Math.Ceiling(elapsed.TotalHours);
                if (hours < 1)
                    hours = 1;
                return ($"已逾期 {hours} 小时", stamp);
            }
            return ($"已逾期 {(int)elapsed.TotalDays} 天", stamp);
        }

        if (p.Stage >= StageDailyBase)
        {
            var start = t.StartAt ?? t.CreatedAt;
            return ("每日提醒", $"起始 {start:M月d日}");
        }

        var reference = t.HasDeadline && t.DueAt.HasValue ? t.DueAt.Value : t.StartAt;
        var refStamp = reference?.ToString("M月d日 HH:mm") ?? "";

        return p.Stage switch
        {
            StageDayBefore => ("明天到期", refStamp),
            StageHourBefore => ("还有 1 小时到期", refStamp),
            StageQuarterBefore => ("还有 15 分钟到期", refStamp),
            _ => ("已到期", refStamp),
        };
    }
}
