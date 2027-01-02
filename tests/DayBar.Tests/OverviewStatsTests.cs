using System;
using System.Collections.Generic;
using System.Linq;
using DayBar.Models;
using DayBar.Services;

namespace DayBar.Tests;

/// <summary>
/// 概览页统计的测试：已完成 / 逾期 / 待办三个列表与全年任务日历。
///
/// 守住两条口径：
///   · 三个列表都按所选时段过滤；待办包含逾期（同一条任务可同时出现在「逾期」和「待办」）；
///   · 年历按任务覆盖的自然日计数，仅起始任务只计起始日，软期限不参与，无时间任务不上年历。
/// </summary>
public class OverviewStatsTests
{
    private static readonly DateTime Today = DateTime.Today;

    private static TaskItem Done(string title, DateTime? doneAt)
        => new() { Title = title, Category = "工作", IsDone = true, DoneAt = doneAt };

    private static TaskItem Pending(string title, DateTime? due = null, bool hasDeadline = false,
                                    DateTime? start = null, DateTime? softDue = null)
        => new()
        {
            Title = title,
            Category = "工作",
            HasDeadline = hasDeadline,
            DueAt = due,
            StartAt = start,
            SoftDue = softDue,
        };

    [Fact]
    public void Range_ScopesDoneOverdueAndPending_AndPendingIncludesOverdue()
    {
        var doneToday = Done("今天完成", Today.AddHours(9));
        var doneOld = Done("十天前完成", Today.AddDays(-10).AddHours(9));
        var doneWithoutStamp = Done("没有完成时刻的老数据", null);
        var overdueRecent = Pending("昨天到期", due: Today.AddDays(-1).AddHours(9), hasDeadline: true);
        var overdueOld = Pending("二十天前到期", due: Today.AddDays(-20).AddHours(9), hasDeadline: true);
        var pendingSoon = Pending("后天到期", due: Today.AddDays(2).AddHours(9), hasDeadline: true);
        var pendingOld = Pending("二十天前到期未做", due: Today.AddDays(-20).AddHours(10), hasDeadline: true);
        var startToday = Pending("今天开始", start: Today.AddHours(8));
        var startOld = Pending("二十天前开始", start: Today.AddDays(-20).AddHours(8));
        var noDate = Pending("没日期");

        var tasks = new List<TaskItem>
        {
            doneToday, doneOld, doneWithoutStamp,
            overdueRecent, overdueOld, pendingSoon, pendingOld,
            startToday, startOld, noDate,
        };

        var week = OverviewStats.Build(tasks, Today, 7);
        Assert.Equal(new[] { doneToday }, week.Done);
        Assert.Equal(new[] { overdueRecent }, week.Overdue);
        // 待办包含逾期：overdueRecent 同时出现在逾期与待办里。
        // 时段是「截至今天」的最近 7 天：后天到期的 pendingSoon 和无日期任务都不在时段内。
        Assert.Equal(new[] { overdueRecent, startToday }, week.Pending);
        Assert.Equal(2, week.Pending.Count);
        Assert.Single(week.Done);
        Assert.Single(week.Overdue);

        var month = OverviewStats.Build(tasks, Today, 30);
        Assert.Equal(new[] { "今天完成", "十天前完成" }, month.Done.Select(t => t.Title).ToArray());
        Assert.Equal(new[] { overdueOld, pendingOld, overdueRecent }, month.Overdue);
        Assert.Equal(5, month.Pending.Count);
        Assert.Contains(overdueOld, month.Pending);
        Assert.Contains(pendingOld, month.Pending);
        Assert.DoesNotContain(pendingSoon, month.Pending);
        Assert.DoesNotContain(noDate, month.Pending);

        var all = OverviewStats.Build(tasks, Today, 0);
        Assert.Equal(3, all.Done.Count);
        Assert.Contains(doneWithoutStamp, all.Done);
        Assert.Equal(3, all.Overdue.Count);
        Assert.Equal(7, all.Pending.Count);
        Assert.Contains(noDate, all.Pending);
    }

    [Fact]
    public void Pending_PutsOverdueTasksFirst()
    {
        var overdue = Pending("已逾期", due: Today.AddDays(-1), hasDeadline: true);
        var later = Pending("以后到期", due: Today.AddDays(3), hasDeadline: true);
        var noDate = Pending("没日期");

        var result = OverviewStats.Build(new[] { later, noDate, overdue }, Today, 0);

        Assert.Equal(new[] { overdue, later, noDate }, result.Pending);
    }

    [Fact]
    public void YearHeat_CountsCoveredDays_IncludingDoneTasks()
    {
        var span = Pending("跨天", start: new DateTime(2026, 1, 1), due: new DateTime(2026, 1, 3), hasDeadline: true);
        var startOnly = Pending("仅起始", start: new DateTime(2026, 1, 5), softDue: new DateTime(2026, 1, 6));
        var softOnly = Pending("只有软期限", start: new DateTime(2026, 3, 1), softDue: new DateTime(2026, 3, 2));
        var doneTask = new TaskItem
        {
            Title = "已完成",
            Category = "工作",
            StartAt = new DateTime(2026, 2, 1),
            DueAt = new DateTime(2026, 2, 1),
            HasDeadline = true,
            IsDone = true,
            DoneAt = new DateTime(2026, 2, 2),
        };
        var noDate = Pending("没日期");
        var crossYear = Pending("跨年", start: new DateTime(2025, 12, 31), due: new DateTime(2026, 1, 1), hasDeadline: true);

        var tasks = new List<TaskItem> { span, startOnly, softOnly, doneTask, noDate, crossYear };
        var heat = OverviewStats.Build(tasks, new DateTime(2026, 12, 15), 0).YearHeat;

        Assert.Equal(2, heat[new DateTime(2026, 1, 1)]); // 跨天 + 跨年
        Assert.Equal(1, heat[new DateTime(2026, 1, 2)]);
        Assert.Equal(1, heat[new DateTime(2026, 1, 3)]);
        Assert.Equal(1, heat[new DateTime(2026, 1, 5)]); // 仅起始只计起始日
        Assert.False(heat.ContainsKey(new DateTime(2026, 1, 6))); // 软期限不参与
        Assert.Equal(1, heat[new DateTime(2026, 2, 1)]); // 已完成也计
        Assert.Equal(1, heat[new DateTime(2026, 3, 1)]);
        Assert.False(heat.ContainsKey(new DateTime(2026, 3, 2)));
        Assert.False(heat.ContainsKey(new DateTime(2025, 12, 31))); // 只统计今天所在自然年
        Assert.False(heat.ContainsKey(new DateTime(2026, 12, 15)));
    }

    [Fact]
    public void Build_HandlesEmptyAndNullLists()
    {
        var empty = OverviewStats.Build(Array.Empty<TaskItem>(), Today, 7);
        Assert.Empty(empty.Done);
        Assert.Empty(empty.Overdue);
        Assert.Empty(empty.Pending);
        Assert.Empty(empty.YearHeat);

        var nullList = OverviewStats.Build(null!, Today, 0);
        Assert.Empty(nullList.Pending);
    }

    /// <summary>
    /// year 参数：热力图可以看指定自然年；0 = 今天所在年（老行为不变）。
    /// 概览页的「任务分布」靠它左右切年份。
    /// </summary>
    [Fact]
    public void YearHeat_FollowsRequestedYear_AndZeroMeansTodayYear()
    {
        var in2025 = Pending("2025 的任务", start: new DateTime(2025, 6, 1));
        var in2026 = Pending("2026 的任务", start: new DateTime(2026, 6, 1));
        var tasks = new List<TaskItem> { in2025, in2026 };
        var today = new DateTime(2026, 12, 15);

        var y2025 = OverviewStats.Build(tasks, today, 0, 2025);
        Assert.Equal(2025, y2025.HeatYear);
        Assert.Equal(1, y2025.YearHeat[new DateTime(2025, 6, 1)]);
        Assert.False(y2025.YearHeat.ContainsKey(new DateTime(2026, 6, 1)));

        var y2026 = OverviewStats.Build(tasks, today, 0, 2026);
        Assert.Equal(2026, y2026.HeatYear);
        Assert.Equal(1, y2026.YearHeat[new DateTime(2026, 6, 1)]);
        Assert.False(y2026.YearHeat.ContainsKey(new DateTime(2025, 6, 1)));

        // 不传 year（0）→ 今天所在年，行为与加参数之前完全一致。
        var current = OverviewStats.Build(tasks, today, 0);
        Assert.Equal(2026, current.HeatYear);
        Assert.Equal(1, current.YearHeat[new DateTime(2026, 6, 1)]);
        Assert.False(current.YearHeat.ContainsKey(new DateTime(2025, 6, 1)));
    }
}
