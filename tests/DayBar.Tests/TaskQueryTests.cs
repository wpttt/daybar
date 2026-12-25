using System.Text.Json;
using DayBar.Agent;
using DayBar.Models;
using DayBar.Services;

namespace DayBar.Tests;

/// <summary>
/// tasks.grouped / tasks.sorted 的测试。
///
/// 这两个命令把「分组」与「排序」规则从客户端搬到了 Core
/// （以前 Swift 侧自己分一遍、自己排一遍，与小组件快照、Windows 常驻条各是各的）。
/// 这里守住：分组边界与顺序、以及排序规则，都跟 Core 的实现一致。
/// </summary>
public class TaskQueryTests
{
    private static (AgentCore core, TempDirectory temp, MainViewModel vm) BuildCore()
    {
        var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        var vm = new MainViewModel(store);
        // MainViewModel 首次构造会灌示例任务（给「首次启动」用的），
        // 这里要的是干净的库，否则分组/排序的断言会被示例数据干扰。
        temp.Execute("DELETE FROM tasks; DELETE FROM subtasks;");
        vm.ReloadFromStore();
        var sync = new SyncService(new SyncStore(store), store);
        var widget = new WidgetBridge(() => new List<TaskGroupDTO>(), _ => { });
        var core = new AgentCore(store, vm, sync, null!, widget);
        return (core, temp, vm);
    }

    private static TaskItem Task(string title, int priority = 1, DateTime? due = null, bool hasDeadline = false,
                                 DateTime? soft = null, bool done = false, string category = "工作",
                                 string? project = null)
        => new()
        {
            Title = title,
            Priority = priority,
            HasDeadline = hasDeadline,
            DueAt = due,
            SoftDue = soft,
            IsDone = done,
            DoneAt = done ? DateTime.Now : null,
            Category = category,
            Project = project,
        };

    [Fact]
    public void Grouped_UsesTheSameSixGroups_AsTheWidgetSnapshot()
    {
        var (core, temp, vm) = BuildCore();
        using var _t = temp;

        // 「今天」用当天 23:59：Core 的 Today 要求「截止日是今天且还没过期」，
        // 用固定的 10:00 会在下午 10 点之后跑测试时变成逾期，today 组就空了。
        vm.Add(Task("今天的活", hasDeadline: true, due: DateTime.Today.AddHours(23).AddMinutes(59)));
        vm.Add(Task("本周的活", hasDeadline: true, due: DateTime.Today.AddDays(3)));
        vm.Add(Task("很久以后", hasDeadline: true, due: DateTime.Today.AddDays(30)));
        vm.Add(Task("没期限", soft: DateTime.Today.AddDays(30)));
        vm.Add(Task("已逾期", hasDeadline: true, due: DateTime.Today.AddHours(-2)));
        var resp = core.Dispatch(new IpcRequest { Id = 1, Cmd = "tasks.grouped" });
        Assert.True(resp.Ok, resp.Error);
        var groups = JsonDocument.Parse(resp.Data!.Value.GetRawText())
            .RootElement.GetProperty("groups").EnumerateArray()
            .Select(g => (Key: g.GetProperty("key").GetString()!, Count: g.GetProperty("tasks").GetArrayLength()))
            .ToList();

        Assert.Equal(
            new[] { "today", "week", "later", "recent", "overdue", "done" },
            groups.Select(g => g.Key).ToArray());

        var byKey = groups.ToDictionary(g => g.Key, g => g.Count);
        Assert.Equal(1, byKey["today"]);
        Assert.Equal(1, byKey["week"]);
        Assert.Equal(1, byKey["later"]);
        Assert.Equal(1, byKey["recent"]);
        Assert.Equal(1, byKey["overdue"]);
        Assert.Equal(0, byKey["done"]);
    }

    [Fact]
    public void Grouped_CanExcludeTheDoneGroup_ForTheMenuBarList()
    {
        var (core, temp, vm) = BuildCore();
        using var _t = temp;

        vm.Add(Task("做完了", done: true));

        var resp = core.Dispatch(new IpcRequest
        {
            Id = 1,
            Cmd = "tasks.grouped",
            Args = JsonSerializer.SerializeToElement(new { doneLimit = 20, includeDone = false }),
        });
        Assert.True(resp.Ok, resp.Error);
        var keys = JsonDocument.Parse(resp.Data!.Value.GetRawText())
            .RootElement.GetProperty("groups").EnumerateArray()
            .Select(g => g.GetProperty("key").GetString()!).ToList();

        Assert.DoesNotContain("done", keys);
        Assert.Equal(5, keys.Count);
    }

    [Fact]
    public void Grouped_WeekGroup_CoversDay7Inclusive_AndExcludesDay8()
    {
        var (core, temp, vm) = BuildCore();
        using var _t = temp;

        // 「本周内」的边界钉死：今天之后第 7 天算本周内，第 8 天算以后到期。
        //
        // ⚠️ 这里跟旧 Swift 版差一天：Swift 侧自己算的 weekEnd 是「今天零点 + 7 天」，
        // 所以第 7 天白天的任务被算进「以后到期」；而 Core 的规则是按**日期**比
        // （"截止日在今天之后 7 天内"），第 7 天算「本周内」。
        // Core 这份是小组件快照和 Windows 常驻条一直在用的规则，
        // 下沉后菜单栏跟它们对齐了——这是收敛，不是改行为。
        vm.Add(Task("第7天", hasDeadline: true, due: DateTime.Today.AddDays(7).AddHours(12)));
        vm.Add(Task("第8天", hasDeadline: true, due: DateTime.Today.AddDays(8).AddHours(12)));

        var resp = core.Dispatch(new IpcRequest { Id = 1, Cmd = "tasks.grouped" });
        Assert.True(resp.Ok, resp.Error);
        var byKey = JsonDocument.Parse(resp.Data!.Value.GetRawText())
            .RootElement.GetProperty("groups").EnumerateArray()
            .ToDictionary(
                g => g.GetProperty("key").GetString()!,
                g => g.GetProperty("tasks").EnumerateArray()
                        .Select(t => t.GetProperty("title").GetString()!).ToList());

        Assert.Equal(new[] { "第7天" }, byKey["week"].ToArray());
        Assert.Equal(new[] { "第8天" }, byKey["later"].ToArray());
    }

    [Fact]
    public void Sorted_AppliesTheFixedOrder_UndoneFirst_ThenPriority_ThenDeadline()
    {
        var (core, temp, vm) = BuildCore();
        using var _t = temp;

        var low = Task("低优先级", priority: 2);
        var high = Task("高优先级", priority: 0);
        var soon = Task("先到期", priority: 1, hasDeadline: true, due: DateTime.Today.AddHours(9));
        var late = Task("后到期", priority: 1, hasDeadline: true, due: DateTime.Today.AddDays(2));
        var finished = Task("已完成", priority: 0, done: true);
        vm.Add(low);
        vm.Add(high);
        vm.Add(soon);
        vm.Add(late);
        vm.Add(finished);

        var resp = core.Dispatch(new IpcRequest
        {
            Id = 1,
            Cmd = "tasks.sorted",
            Args = JsonSerializer.SerializeToElement(new { category = "全部", includeDone = true }),
        });
        Assert.True(resp.Ok, resp.Error);
        var titles = JsonDocument.Parse(resp.Data!.Value.GetRawText())
            .RootElement.GetProperty("tasks").EnumerateArray()
            .Select(t => t.GetProperty("title").GetString()!).ToList();

        // 未完成在前 → 优先级高在前 → 有截止时间在前 → 截止时间由近到远
        Assert.Equal(
            new[] { "高优先级", "先到期", "后到期", "低优先级", "已完成" },
            titles.ToArray());
    }

    [Fact]
    public void Sorted_FiltersByCategory_AndCanExcludeDone()
    {
        var (core, temp, vm) = BuildCore();
        using var _t = temp;

        vm.Add(Task("工作一件", category: "工作"));
        vm.Add(Task("学习一件", category: "学习"));
        vm.Add(Task("工作完成", category: "工作", done: true));

        var byCategory = JsonDocument.Parse(core.Dispatch(new IpcRequest
        {
            Id = 1,
            Cmd = "tasks.sorted",
            Args = JsonSerializer.SerializeToElement(new { category = "学习", includeDone = true }),
        }).Data!.Value.GetRawText())
            .RootElement.GetProperty("tasks").EnumerateArray()
            .Select(t => t.GetProperty("title").GetString()!).ToList();

        Assert.Equal(new[] { "学习一件" }, byCategory.ToArray());

        var noDone = JsonDocument.Parse(core.Dispatch(new IpcRequest
        {
            Id = 1,
            Cmd = "tasks.sorted",
            Args = JsonSerializer.SerializeToElement(new { category = "工作", includeDone = false }),
        }).Data!.Value.GetRawText())
            .RootElement.GetProperty("tasks").EnumerateArray()
            .Select(t => t.GetProperty("title").GetString()!).ToList();

        Assert.Equal(new[] { "工作一件" }, noDone.ToArray());
    }

    [Fact]
    public void Sorted_FiltersByProject_AndTrimsTheProjectName()
    {
        var (core, temp, vm) = BuildCore();
        using var _t = temp;

        vm.Add(Task("预算评审", project: "预算"));
        vm.Add(Task("合同条款", project: " 合同 "));
        vm.Add(Task("没有项目"));

        var byProject = JsonDocument.Parse(core.Dispatch(new IpcRequest
        {
            Id = 1,
            Cmd = "tasks.sorted",
            Args = JsonSerializer.SerializeToElement(new { category = "全部", project = "合同", includeDone = true }),
        }).Data!.Value.GetRawText())
            .RootElement.GetProperty("tasks").EnumerateArray()
            .Select(t => t.GetProperty("title").GetString()!).ToList();

        // 项目名两端有空格也要匹配上（两边都比对去空格后的名字）。
        Assert.Equal(new[] { "合同条款" }, byProject.ToArray());

        // 不给项目参数 = 不按项目筛（老客户端不受影响）。
        var noProject = JsonDocument.Parse(core.Dispatch(new IpcRequest
        {
            Id = 1,
            Cmd = "tasks.sorted",
            Args = JsonSerializer.SerializeToElement(new { category = "全部", includeDone = true }),
        }).Data!.Value.GetRawText())
            .RootElement.GetProperty("tasks").EnumerateArray()
            .Select(t => t.GetProperty("title").GetString()!).ToList();

        Assert.Equal(3, noProject.Count);
    }
}
