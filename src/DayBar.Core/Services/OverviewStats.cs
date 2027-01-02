using System;
using System.Collections.Generic;
using System.Linq;
using DayBar.Models;

namespace DayBar.Services;

/// <summary>
/// 概览页统计：已完成 / 逾期 / 待办三列表与全年任务日历的每日计数。
///
/// 与 <see cref="TaskStats"/> 分开，避免影响 macOS 的 tasks.stats 语义。
/// KPI 数字直接取三个列表的 Count，保证与列表面板一致。
/// </summary>
public static class OverviewStats
{
    public sealed class Result
    {
        /// <summary>所选时段内完成的任务（完成时间倒序）。</summary>
        public List<TaskItem> Done { get; init; } = new();
        /// <summary>所选时段内到期的逾期任务（截止时间升序）。</summary>
        public List<TaskItem> Overdue { get; init; } = new();
        /// <summary>所选时段内的未完成任务（含逾期；逾期优先，再按时间升序）。</summary>
        public List<TaskItem> Pending { get; init; } = new();
        /// <summary>今天所在自然年、每一天上的任务数（按任务覆盖区间计数，含已完成）。</summary>
        public Dictionary<DateTime, int> YearHeat { get; init; } = new();
        /// <summary>热力图实际统计的自然年（请求的 year，或今天所在年）。</summary>
        public int HeatYear { get; init; }
    }

    /// <param name="tasks">全部任务。</param>
    /// <param name="today">今天（只用日期）。</param>
    /// <param name="rangeDays">7 / 30 / 0（0 = 全部，不按时段过滤）。</param>
    /// <param name="year">热力图的自然年；0 = 今天所在年。</param>
    public static Result Build(IEnumerable<TaskItem> tasks, DateTime today, int rangeDays, int year = 0)
    {
        var list = tasks?.ToList() ?? new List<TaskItem>();
        var day = today.Date;
        var rangeStart = rangeDays > 0 ? day.AddDays(-(rangeDays - 1)) : DateTime.MinValue;

        bool InRange(DateTime? time) => rangeDays == 0
            || (time.HasValue && time.Value.Date >= rangeStart && time.Value.Date <= day);
        DateTime? RefTime(TaskItem t) => t.HasDeadline ? t.DueAt : t.StartAt;

        var done = list
            .Where(t => t.IsDone && (rangeDays == 0 || (t.DoneAt.HasValue && t.DoneAt.Value.Date >= rangeStart && t.DoneAt.Value.Date <= day)))
            .OrderByDescending(t => t.DoneAt ?? t.CreatedAt)
            .ThenBy(t => t.Id)
            .ToList();

        var overdue = list
            .Where(t => !t.IsDone && t.IsOverdue && InRange(t.DueAt))
            .OrderBy(t => t.DueAt)
            .ThenBy(t => t.Id)
            .ToList();

        var pending = list
            .Where(t => !t.IsDone && InRange(RefTime(t)))
            .OrderBy(t => t.IsOverdue ? 0 : 1)
            .ThenBy(t => RefTime(t) ?? DateTime.MaxValue)
            .ThenBy(t => t.Priority)
            .ThenBy(t => t.Id)
            .ToList();

        var heatYear = year > 0 ? year : day.Year;
        var yearStart = new DateTime(heatYear, 1, 1);
        var yearEnd = new DateTime(heatYear, 12, 31);
        var yearMap = CalendarQuery.Build(list, yearStart, yearEnd).Days
            .ToDictionary(d => d.Date, d => d.Items.Count);

        return new Result
        {
            Done = done,
            Overdue = overdue,
            Pending = pending,
            YearHeat = yearMap,
            HeatYear = heatYear,
        };
    }
}
