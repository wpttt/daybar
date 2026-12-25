using System;
using System.Collections.Generic;
using System.Linq;
using DayBar.Models;

namespace DayBar.Services;

/// <summary>
/// 任务列表的**派生查询**：分组与排序。
///
/// 规则只在这里一份：
///   · 分组（今日到期 / 本周内 / 以后到期 / 待安排 / 逾期 / 已完成）
///     —— 直接用 MainViewModel 的 Today/ThisWeek/Later/Recent/Overdue/Done，
///     与小组件快照、常驻条、Windows 端完全一致；
///   · 排序（未完成 → 优先级 → 有截止时间 → 截止时间由近到远 → id）
///     —— 以前写在 Swift 的 AllTasksView 里，Windows 端另有一份，
///     两边的「全部任务」列表顺序可能不一样。
///
/// agent 的 <c>tasks.grouped</c> / <c>tasks.sorted</c> 命令与小组件快照都走这里，
/// 客户端只负责渲染。
/// </summary>
public static class TaskQuery
{
    /// <summary>一个分组（key 供客户端判断语义，title 直接显示）。</summary>
    public sealed record Group(string Key, string Title, List<TaskItem> Tasks);

    /// <summary>分组顺序固定：今日到期 → 本周内 → 以后到期 → 待安排 → 逾期 → 已完成。</summary>
    public static readonly (string Key, string Title)[] GroupOrder =
    {
        ("today", "今日到期"),
        ("week", "本周内"),
        ("later", "以后到期"),
        ("recent", "待安排"),
        ("overdue", "逾期"),
        ("done", "已完成"),
    };

    /// <summary>
    /// 按六个分组整理任务。
    /// </summary>
    /// <param name="vm">数据源。</param>
    /// <param name="doneLimit">「已完成」组最多取几条；0 = 不限。</param>
    /// <param name="includeDone">是否包含「已完成」组（菜单栏待办列表不要它）。</param>
    public static List<Group> Grouped(MainViewModel vm, int doneLimit = 20, bool includeDone = true)
    {
        var done = vm.Done;
        if (doneLimit > 0)
            done = done.Take(doneLimit);

        var map = new Dictionary<string, List<TaskItem>>
        {
            ["today"] = vm.Today.ToList(),
            ["week"] = vm.ThisWeek.ToList(),
            ["later"] = vm.Later.ToList(),
            ["recent"] = vm.Recent.ToList(),
            ["overdue"] = vm.Overdue.ToList(),
            ["done"] = done.ToList(),
        };

        var result = new List<Group>();
        foreach (var (key, title) in GroupOrder)
        {
            if (!includeDone && key == "done")
                continue;
            result.Add(new Group(key, title, map[key]));
        }
        return result;
    }

    /// <summary>
    /// 「全部任务」页的扁平列表：按分类/项目筛选 + 可选包含已完成 + 固定排序。
    /// </summary>
    /// <param name="tasks">全部任务。</param>
    /// <param name="category">分类筛选；null 或「全部」表示不限。</param>
    /// <param name="includeDone">是否包含已完成的任务。</param>
    /// <param name="project">项目筛选；null 或「全部」表示不限。
    ///   与分类是**二选一**（一条任务只属于一个项目，项目本身已经说明了分类），
    ///   所以两边同时生效时结果必然为空——UI 侧负责选中一边就清掉另一边。</param>
    public static List<TaskItem> Sorted(IEnumerable<TaskItem> tasks, string? category, bool includeDone,
                                        string? project = null)
    {
        var wanted = string.IsNullOrEmpty(project) || project == "全部" ? null : project.Trim();
        var filtered = tasks.Where(t =>
        {
            if (!includeDone && t.IsDone)
                return false;
            if (!string.IsNullOrEmpty(category) && category != "全部" && t.Category != category)
                return false;
            if (wanted is not null
                && !string.Equals(t.Project?.Trim(), wanted, StringComparison.Ordinal))
                return false;
            return true;
        });
        var result = filtered.ToList();
        result.Sort(OrderedBefore);
        return result;
    }

    /// <summary>
    /// 排序规则：未完成在前 → 优先级高在前 → 有截止时间在前 → 截止时间由近到远 → id。
    /// </summary>
    public static int OrderedBefore(TaskItem a, TaskItem b)
    {
        if (a.IsDone != b.IsDone)
            return a.IsDone ? 1 : -1;
        if (a.Priority != b.Priority)
            return a.Priority.CompareTo(b.Priority);
        var aDue = a.DueAt;
        var bDue = b.DueAt;
        if (aDue.HasValue != bDue.HasValue)
            return aDue.HasValue ? -1 : 1;
        if (aDue.HasValue && bDue.HasValue && aDue != bDue)
            return aDue.Value.CompareTo(bDue.Value);
        return a.Id.CompareTo(b.Id);
    }
}
