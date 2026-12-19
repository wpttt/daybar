using System;
using System.Collections.Generic;
using System.Linq;
using DayBar.Models;

namespace DayBar.Services;

/// <summary>
/// 汇总统计：复盘页的 KPI / 近 7 天完成柱状图 / 分类占比 / 最近完成，
/// 以及「已完成」页的列表、菜单栏的待办计数。
///
/// 这段以前散在两处：
///   · macOS 的 ReviewView / WorkbenchView / MenuTaskList 里各写一遍，
///     而且**全都写在 <c>body</c> 里**——每重绘一次就把全部任务重扫一遍
///     （复盘页更狠：7 天柱状图是 7 次全量遍历，分类占比、待办数各一次）；
///   · Windows 的 ReviewPage / DonePage 里又是一份。
///
/// 现在规则只在 Core 一份，agent 通过 <c>tasks.stats</c> 一次性下发，
/// 客户端只读现成的结果——body 里不再有任何 O(任务数) 的计算。
///
/// 语义与旧实现逐条对齐：
///   · 「已完成」按完成时刻倒序；没有完成时刻的老数据排最后
///     （OrderByDescending(DoneAt ?? DateTime.MinValue)）；
///   · 近 N 天按完成时刻落在 [当天 0 点, 次日 0 点) 计数，最后一项是今天；
///   · 分类占比：固定分类在前（只列有数的），其余按名字（Ordinal）排在后面；
///   · 「最近完成」只含有完成时刻的，按完成时刻倒序取前 N 条。
/// </summary>
public static class TaskStats
{
    /// <summary>某一天的完成数。</summary>
    public sealed record DayCount(long DayKey, int Count);

    /// <summary>某个分类的已完成数。</summary>
    public sealed record CategoryCount(string Name, int Count);

    /// <summary>汇总结果。</summary>
    public sealed class Stats
    {
        /// <summary>已完成任务总数。</summary>
        public int DoneCount { get; init; }
        /// <summary>已逾期（未完成且过了截止时刻）的任务数。</summary>
        public int OverdueCount { get; init; }
        /// <summary>未完成任务总数。</summary>
        public int PendingCount { get; init; }
        /// <summary>最近 N 天（含今天）的完成数，从最早的一天排起。</summary>
        public List<DayCount> Week { get; init; } = new();
        /// <summary>已完成的分类分布（固定分类在前，其余按名字排序）。</summary>
        public List<CategoryCount> Categories { get; init; } = new();
        /// <summary>全部已完成的任务（按完成时刻倒序）。</summary>
        public List<TaskItem> Done { get; init; } = new();
        /// <summary>最近完成的若干条（只含有完成时刻的，按完成时刻倒序）。</summary>
        public List<TaskItem> RecentDone { get; init; } = new();
    }

    /// <summary>
    /// 算汇总统计。
    /// </summary>
    /// <param name="tasks">全部任务。</param>
    /// <param name="today">今天（本地自然日）。</param>
    /// <param name="weekDays">近多少天（含今天）。</param>
    /// <param name="recentLimit">「最近完成」取几条。</param>
    public static Stats Build(IEnumerable<TaskItem> tasks, DateTime today, int weekDays = 7, int recentLimit = 8)
    {
        var list = tasks.ToList();

        // 已完成：按完成时刻倒序；没有完成时刻的老数据排最后。
        var done = list.Where(t => t.IsDone)
                       .OrderByDescending(t => t.DoneAt ?? DateTime.MinValue)
                       .ToList();

        var stats = new Stats
        {
            DoneCount = done.Count,
            OverdueCount = list.Count(t => t.IsOverdue),
            PendingCount = list.Count(t => !t.IsDone),
            Done = done,
            RecentDone = done.Where(t => t.DoneAt.HasValue).Take(recentLimit).ToList(),
        };

        // 近 N 天（含今天）：从最早的一天排起，最后一项是今天。
        // 先把完成的任务按自然日分桶，避免每一天都重扫一遍全部任务。
        var byDay = new Dictionary<DateTime, int>();
        foreach (var t in done)
        {
            if (!t.DoneAt.HasValue)
                continue;
            var d = t.DoneAt.Value.Date;
            byDay[d] = byDay.GetValueOrDefault(d) + 1;
        }
        for (var offset = weekDays - 1; offset >= 0; offset--)
        {
            var day = today.AddDays(-offset).Date;
            stats.Week.Add(new DayCount(LocalDate.DayKey(day), byDay.GetValueOrDefault(day)));
        }

        // 分类分布：固定分类在前（只列有数的），其余按名字排在后面。
        var counts = new Dictionary<string, int>();
        foreach (var t in done)
            counts[t.Category] = counts.GetValueOrDefault(t.Category) + 1;

        var known = new HashSet<string>(DayBarMeta.Categories);
        foreach (var name in DayBarMeta.Categories)
        {
            if (counts.TryGetValue(name, out var c) && c > 0)
                stats.Categories.Add(new CategoryCount(name, c));
        }
        foreach (var name in counts.Keys.Where(n => !known.Contains(n)).OrderBy(n => n, StringComparer.Ordinal))
        {
            if (counts[name] > 0)
                stats.Categories.Add(new CategoryCount(name, counts[name]));
        }

        return stats;
    }
}
