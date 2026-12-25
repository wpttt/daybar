using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using DayBar.Agent;
using DayBar.Models;
using DayBar.Services;

namespace DayBar.Tests;

/// <summary>
/// tasks.stats 的测试。
///
/// 汇总统计以前散在 Swift 的几个视图里，而且**全都写在 body 里**——
/// 光复盘页的「近 7 天」柱状图就是 7 遍全量遍历，每重绘一次就重来一遍。
/// 现在规则在 Core 的 TaskStats 里，agent 通过 tasks.stats 下发。
/// 这里守住它的语义没变。
/// </summary>
public class TaskStatsTests
{
    /// <summary>固定「今天」，免得测试结果随运行时刻漂移。</summary>
    private static readonly DateTime Today = new(2026, 12, 15);

    private static TaskItem Done(string title, DateTime doneAt, string category = "工作", string? project = null)
        => new() { Title = title, Category = category, IsDone = true, DoneAt = doneAt, Project = project };

    /// <summary>「没有完成时刻的老数据」：先置 IsDone（会自动补一个完成时刻）再抹掉。</summary>
    private static TaskItem DoneWithoutStamp(string title)
        => new() { Title = title, Category = "工作", IsDone = true, DoneAt = null };

    private static TaskItem Pending(string title, string category = "工作",
                                    DateTime? due = null, bool hasDeadline = false)
        => new() { Title = title, Category = category, HasDeadline = hasDeadline, DueAt = due };

    [Fact]
    public void Week_CountsTasksCompletedOnEachOfTheLastSevenDays()
    {
        var tasks = new List<TaskItem>
        {
            Done("6天前", Today.AddDays(-6).AddHours(10)),
            Done("3天前", Today.AddDays(-3).AddHours(10)),
            Done("今天", Today.AddHours(9)),
            Done("更早（不在窗口内）", Today.AddDays(-8).AddHours(10)),
        };

        var s = TaskStats.Build(tasks, Today);

        Assert.Equal(7, s.Week.Count);
        // 从最早的一天排起，最后一项是今天。
        Assert.Equal(new[] { 1, 0, 0, 1, 0, 0, 1 }, s.Week.Select(w => w.Count).ToArray());
        Assert.Equal(LocalDate.DayKey(Today), s.Week[^1].DayKey);
        Assert.Equal(LocalDate.DayKey(Today.AddDays(-6)), s.Week[0].DayKey);
    }

    [Fact]
    public void Categories_PutFixedCategoriesFirst_AndSortTheRestByName()
    {
        var tasks = new List<TaskItem>
        {
            Done("个人", Today, "个人"),
            Done("学习", Today, "学习"),
            Done("工作", Today, "工作"),
            Done("自定义甲", Today, "Archive"),
            Done("自定义乙", Today, "Misc"),
        };

        var s = TaskStats.Build(tasks, Today);

        // 固定分类在前（没做过的分类不列），其余按名字（Ordinal）排在后面。
        Assert.Equal(
            new[] { "工作", "学习", "个人", "Archive", "Misc" },
            s.Categories.Select(c => c.Name).ToArray());
        Assert.All(s.Categories, c => Assert.Equal(1, c.Count));
    }

    [Fact]
    public void Done_IsSortedByDoneAtDescending_AndTasksWithoutDoneAtGoLast()
    {
        var tasks = new List<TaskItem>
        {
            Done("最早", Today.AddDays(-2)),
            Done("最近", Today),
            DoneWithoutStamp("没有完成时刻的老数据"),
        };

        var s = TaskStats.Build(tasks, Today);

        Assert.Equal(
            new[] { "最近", "最早", "没有完成时刻的老数据" },
            s.Done.Select(t => t.Title).ToArray());
    }

    [Fact]
    public void RecentDone_SkipsTasksWithoutDoneAt_AndKeepsAtMostN()
    {
        var tasks = new List<TaskItem>
        {
            Done("1", Today.AddDays(-3)),
            Done("2", Today.AddDays(-2)),
            Done("3", Today.AddDays(-1)),
            Done("4", Today),
            DoneWithoutStamp("没有完成时刻的老数据"),
        };

        var s = TaskStats.Build(tasks, Today, recentLimit: 3);

        Assert.Equal(new[] { "4", "3", "2" }, s.RecentDone.Select(t => t.Title).ToArray());
    }

    [Fact]
    public void Counts_SeparatePendingFromOverdue()
    {
        var tasks = new List<TaskItem>
        {
            Pending("普通待办"),
            Pending("已逾期", due: DateTime.Now.AddHours(-2), hasDeadline: true),
            new TaskItem
            {
                Title = "逾期前就做完了",
                Category = "工作",
                HasDeadline = true,
                DueAt = DateTime.Now.AddHours(-2),
                IsDone = true,
                DoneAt = Today,
            },
            Done("已完成", Today),
        };

        var s = TaskStats.Build(tasks, Today);

        Assert.Equal(2, s.PendingCount);   // 普通待办 + 已逾期
        Assert.Equal(1, s.OverdueCount);   // 只有还没做的那条算逾期
        Assert.Equal(2, s.DoneCount);
    }

    [Fact]
    public void Command_ReturnsTheSameNumbers_AsTheCoreQuery()
    {
        var (core, temp, vm) = BuildCore();
        using var _t = temp;

        vm.Add(Done("昨天做的", DateTime.Today.AddDays(-1).AddHours(10)));
        vm.Add(Pending("还没做"));
        vm.Add(Pending("早过了", due: DateTime.Now.AddHours(-2), hasDeadline: true));

        var resp = core.Dispatch(new IpcRequest { Id = 1, Cmd = "tasks.stats" });
        Assert.True(resp.Ok, resp.Error);
        var root = JsonDocument.Parse(resp.Data!.Value.GetRawText()).RootElement;

        Assert.Equal(1, root.GetProperty("doneCount").GetInt32());
        Assert.Equal(2, root.GetProperty("pendingCount").GetInt32());
        Assert.Equal(1, root.GetProperty("overdueCount").GetInt32());
        Assert.Equal(7, root.GetProperty("week").GetArrayLength());
        // 「昨天」那格（倒数第 2 格）记 1。
        Assert.Equal(1, root.GetProperty("week").EnumerateArray().ElementAt(5)
            .GetProperty("count").GetInt32());
        Assert.Equal("昨天做的",
            root.GetProperty("done").EnumerateArray().First().GetProperty("title").GetString());
        Assert.Equal("昨天做的",
            root.GetProperty("recentDone").EnumerateArray().First().GetProperty("title").GetString());
    }

    [Fact]
    public void Range_OnlyCountsTasksCompletedInsideTheWindow()
    {
        var tasks = new List<TaskItem>
        {
            Done("3天前", Today.AddDays(-3).AddHours(10)),
            Done("10天前", Today.AddDays(-10).AddHours(10)),
            Done("今天", Today.AddHours(9)),
        };

        // 不限时段：全部都算。
        Assert.Equal(3, TaskStats.Build(tasks, Today).DoneCount);

        // 近 7 天：10 天前那条出局。
        var week = TaskStats.Build(tasks, Today, rangeDays: 7);
        Assert.Equal(2, week.DoneCount);
        Assert.Equal(7, week.RangeDays);
        // 完成列表按完成时刻倒序：今天那条在前面。
        Assert.Equal(new[] { "今天", "3天前" }, week.Done.Select(t => t.Title).ToArray());
        // 最近完成也只取时段内的。
        Assert.Equal(new[] { "今天", "3天前" }, week.RecentDone.Select(t => t.Title).ToArray());

        // 近 30 天：都在窗口内。
        Assert.Equal(3, TaskStats.Build(tasks, Today, rangeDays: 30).DoneCount);
    }

    [Fact]
    public void Range_LeavesOverdueAndPendingAlone()
    {
        var tasks = new List<TaskItem>
        {
            Pending("普通待办"),
            Pending("已逾期", due: DateTime.Now.AddHours(-2), hasDeadline: true),
        };

        var s = TaskStats.Build(tasks, Today, rangeDays: 7);

        // 逾期与待办是**当前状态**，不随时段变（与 Windows 端一致）。
        Assert.Equal(1, s.OverdueCount);
        Assert.Equal(2, s.PendingCount);
    }

    [Fact]
    public void Projects_GroupDoneTasksByProject_WithTheOnesWithoutProjectTogether()
    {
        var tasks = new List<TaskItem>
        {
            Done("预算一", Today, project: "预算"),
            Done("预算二", Today, project: "预算"),
            Done("预算三", Today, project: " 预算 "),
            Done("合同", Today, project: "合同"),
            Done("没填项目", Today),
        };

        var s = TaskStats.Build(tasks, Today);

        // 数量倒序；同数按名字（Ordinal）。项目名两端空格先去掉。
        Assert.Equal(new[] { "预算", "合同", "未填项目" }, s.Projects.Select(p => p.Name).ToArray());
        Assert.Equal(new[] { 3, 1, 1 }, s.Projects.Select(p => p.Count).ToArray());
    }

    [Fact]
    public void Command_SupportsTheDaysArgument_AndReturnsProjectStats()
    {
        var (core, temp, vm) = BuildCore();
        using var _t = temp;

        vm.Add(Done("今天做的", DateTime.Today.AddHours(9), project: "预算"));
        vm.Add(Done("很久以前", DateTime.Today.AddDays(-40).AddHours(9), project: "预算"));

        // 不传 days = 老行为：不限时段，柱状图 7 天。
        var all = JsonDocument.Parse(core.Dispatch(new IpcRequest { Id = 1, Cmd = "tasks.stats" })
            .Data!.Value.GetRawText()).RootElement;
        Assert.Equal(2, all.GetProperty("doneCount").GetInt32());
        Assert.Equal(7, all.GetProperty("week").GetArrayLength());
        Assert.Equal(0, all.GetProperty("rangeDays").GetInt32());
        Assert.Equal("预算", all.GetProperty("projects").EnumerateArray()
            .First().GetProperty("name").GetString());

        // days=7：只统计近 7 天，柱状图也是 7 天。
        var week = JsonDocument.Parse(core.Dispatch(new IpcRequest
        {
            Id = 2,
            Cmd = "tasks.stats",
            Args = JsonSerializer.SerializeToElement(new { days = 7 }),
        }).Data!.Value.GetRawText()).RootElement;
        Assert.Equal(1, week.GetProperty("doneCount").GetInt32());
        Assert.Equal(7, week.GetProperty("week").GetArrayLength());
        Assert.Equal(7, week.GetProperty("rangeDays").GetInt32());
        Assert.Equal(1, week.GetProperty("projects").EnumerateArray()
            .First().GetProperty("count").GetInt32());

        // days=0：全部时间，柱状图取最近 30 天。
        var every = JsonDocument.Parse(core.Dispatch(new IpcRequest
        {
            Id = 3,
            Cmd = "tasks.stats",
            Args = JsonSerializer.SerializeToElement(new { days = 0 }),
        }).Data!.Value.GetRawText()).RootElement;
        Assert.Equal(2, every.GetProperty("doneCount").GetInt32());
        Assert.Equal(30, every.GetProperty("week").GetArrayLength());
    }

    private static (AgentCore core, TempDirectory temp, MainViewModel vm) BuildCore()
    {
        var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        var vm = new MainViewModel(store);
        // MainViewModel 首次构造会灌示例任务，这里要的是干净的库。
        temp.Execute("DELETE FROM tasks; DELETE FROM subtasks;");
        vm.ReloadFromStore();
        var sync = new SyncService(new SyncStore(store), store);
        var widget = new WidgetBridge(() => new List<TaskGroupDTO>(), _ => { });
        var core = new AgentCore(store, vm, sync, null!, widget);
        return (core, temp, vm);
    }
}
