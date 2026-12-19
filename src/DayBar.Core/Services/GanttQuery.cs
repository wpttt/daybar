using System;
using System.Collections.Generic;
using System.Linq;
using DayBar.Models;

namespace DayBar.Services;

/// <summary>
/// 甘特图派生数据：时间窗里可见的任务条，按分类分组并排好序。
///
/// 这段以前写在 Swift 的 GanttView 里（buildLayout 里的过滤 + 分组 + 排序），
/// 每渲染一次就把全部任务重扫一遍。现在规则只在 Core 一份，
/// agent 通过 <c>tasks.gantt</c> 下发，客户端只做像素排布。
///
/// 语义与旧 Swift 版逐条对齐：
///   · 填了截止时间的任务：起点 = 起始时间，没有就取「截止时间 − 24 小时」，
///     终点 = 截止时间；起止倒挂时终点取起点（画成一条）；
///   · 没填截止时间的任务：只在起始日（没有则软期限）画一个小方点；
///   · 落在时间窗外的任务不出现；
///   · 分类分组顺序 = 全局分类表顺序，分类表里没有的分类排在后面按名字排。
/// </summary>
public static class GanttQuery
{
    /// <summary>时间窗里的一条任务。</summary>
    public sealed record Row(TaskItem Task, int From, int To, bool IsPoint);

    /// <summary>一个分类下的一组任务。</summary>
    public sealed class Group
    {
        public string Category { get; init; } = "";
        /// <summary>组内任务，按「起点 → 标题」排好。</summary>
        public List<Row> Rows { get; init; } = new();
    }

    /// <summary>
    /// 计算时间窗内的任务条。
    /// </summary>
    /// <param name="tasks">全部任务。</param>
    /// <param name="windowStart">时间窗左端（本地自然日零点）。</param>
    /// <param name="days">时间窗长度（天）。</param>
    public static List<Group> Build(IEnumerable<TaskItem> tasks, DateTime windowStart, int days)
    {
        var baseDate = windowStart.Date;
        var lastDay = days - 1;

        // 相对时间窗左端的天偏移。
        // DateTime 相减得到的是「墙上时间」的差（DateTime 不知道夏令时），
        // 正好等于 Swift 侧 dateComponents([.day]) 的日历天差值。
        int DayOffset(DateTime d) => (d.Date - baseDate).Days;

        var rows = new List<Row>();
        foreach (var t in tasks)
        {
            if (t.HasDeadline)
            {
                // 填了「有截止时间」但没有具体时刻：跳过。
                if (t.DueAt == null)
                    continue;
                var due = t.DueAt.Value;
                // 没有起始时间就按「截止时间 − 24 小时」算（与旧 Swift 版一致）。
                var startRaw = t.StartAt ?? due.AddSeconds(-86_400);
                var i0 = DayOffset(startRaw);
                var i1 = Math.Max(i0, DayOffset(due));
                if (i1 < 0 || i0 > lastDay)
                    continue;
                rows.Add(new Row(t, i0, i1, false));
            }
            else
            {
                // 没有截止时间：只在开始那天画一个小方点。
                var any = t.StartAt ?? t.SoftDue ?? t.DueAt;
                if (any == null)
                    continue;
                var i = DayOffset(any.Value);
                if (i < 0 || i > lastDay)
                    continue;
                rows.Add(new Row(t, i, i, true));
            }
        }

        var groups = new List<Group>();
        foreach (var kv in rows.GroupBy(r => r.Task.Category))
        {
            groups.Add(new Group
            {
                Category = kv.Key,
                Rows = kv
                    .OrderBy(r => r.From)
                    .ThenBy(r => r.Task.Title, StringComparer.Ordinal)
                    .ToList(),
            });
        }

        // 分类顺序：全局分类表在前，表里没有的分类排后面并按名字排。
        var order = DayBarMeta.Categories;
        int Rank(string category)
        {
            var i = Array.IndexOf(order, category);
            return i >= 0 ? i : order.Length;
        }
        groups = groups
            .OrderBy(g => Rank(g.Category))
            .ThenBy(g => g.Category, StringComparer.Ordinal)
            .ToList();

        return groups;
    }
}
