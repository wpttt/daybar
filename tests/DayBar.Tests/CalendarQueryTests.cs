using System.Text.Json;
using DayBar.Agent;
using DayBar.Models;
using DayBar.Services;

namespace DayBar.Tests;

/// <summary>
/// tasks.calendar / tasks.gantt 的测试。
///
/// 这两条命令把「哪一天上有什么」「时间窗里有哪些条」两条派生规则从客户端搬到了 Core
/// （以前 Swift 的 CalendarView 里有 buildIndex、GanttView 里有可见任务过滤，
/// 两处都写在 body 里，每渲染一次就重扫一遍全部任务）。
/// 这里守住：跨天任务经过的每一天、组内顺序、圆点与横条的分流、时间窗的偏移。
/// </summary>
public class CalendarQueryTests
{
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

    private static TaskItem Task(string title, int priority = 1, DateTime? due = null, bool hasDeadline = false,
                                 DateTime? start = null, DateTime? soft = null, bool done = false, string category = "工作")
        => new()
        {
            Title = title,
            Priority = priority,
            HasDeadline = hasDeadline,
            DueAt = due,
            StartAt = start,
            SoftDue = soft,
            IsDone = done,
            DoneAt = done ? DateTime.Now : null,
            Category = category,
        };

    private static JsonElement Call(AgentCore core, string cmd, object? args = null)
    {
        var req = new IpcRequest { Id = 1, Cmd = cmd };
        if (args != null)
            req.Args = JsonSerializer.SerializeToElement(args);
        var resp = core.Dispatch(req);
        Assert.True(resp.Ok, resp.Error);
        return JsonDocument.Parse(resp.Data!.Value.GetRawText()).RootElement;
    }

    /// 某个本地自然日零点对应的 epoch 毫秒（客户端用它当键，必须对得上）。
    private static long Key(DateTime day) => LocalDate.DayKey(day);

    [Fact]
    public void Calendar_MultiDayTask_AppearsOnEveryDayItSpans()
    {
        var (core, temp, vm) = BuildCore();
        using var _t = temp;

        var from = DateTime.Today.AddDays(2);
        var to = DateTime.Today.AddDays(4);
        vm.Add(Task("跨三天的活", hasDeadline: true, start: from, due: to));

        var data = Call(core, "tasks.calendar", new { month = DateTime.Today.ToString("yyyy-MM") });
        var days = data.GetProperty("days").EnumerateArray().ToList();

        // 起点、经过的中间天、终点，一共三天。
        var keys = days.Select(d => d.GetProperty("dayKey").GetInt64()).ToList();
        Assert.Contains(Key(from), keys);
        Assert.Contains(Key(to), keys);
        Assert.Contains(Key(from.AddDays(1)), keys);
        // 只在这三天里。
        Assert.Equal(3, days.Count);

        // 每一段横条都指向同一个任务，且区间是完整的 2 → 4。
        foreach (var d in days)
        {
            var bars = d.GetProperty("bars").EnumerateArray().ToList();
            Assert.Single(bars);
            Assert.Equal("跨三天的活", bars[0].GetProperty("task").GetProperty("title").GetString());
            Assert.Equal(Key(from), bars[0].GetProperty("from").GetInt64());
            Assert.Equal(Key(to), bars[0].GetProperty("to").GetInt64());
            Assert.True(bars[0].GetProperty("task").GetProperty("hasDeadline").GetBoolean());
        }
    }

    [Fact]
    public void Calendar_SingleDayTask_IsADot_NotABar()
    {
        var (core, temp, vm) = BuildCore();
        using var _t = temp;

        var day = DateTime.Today.AddDays(1);
        vm.Add(Task("单日活", hasDeadline: true, due: day));

        var data = Call(core, "tasks.calendar", new { month = DateTime.Today.ToString("yyyy-MM") });
        var d = data.GetProperty("days").EnumerateArray()
            .Single(x => x.GetProperty("dayKey").GetInt64() == Key(day));

        // 单日任务不出横条。
        Assert.Empty(d.GetProperty("bars").EnumerateArray());
        // 但在当天的列表里（右侧面板要看得到）。
        var items = d.GetProperty("items").EnumerateArray().ToList();
        Assert.Single(items);
        Assert.False(items[0].GetProperty("isMultiDay").GetBoolean());
    }

    [Fact]
    public void Calendar_TaskWithoutAnyDate_IsNotOnTheGrid()
    {
        var (core, temp, vm) = BuildCore();
        using var _t = temp;

        vm.Add(Task("没期限"));

        var data = Call(core, "tasks.calendar", new { month = DateTime.Today.ToString("yyyy-MM") });
        Assert.Empty(data.GetProperty("days").EnumerateArray());
    }

    [Fact]
    public void Calendar_DayItems_AreOrdered_UndoneFirst_ThenPriority_ThenTitle()
    {
        var (core, temp, vm) = BuildCore();
        using var _t = temp;

        var day = DateTime.Today.AddDays(1);
        vm.Add(Task("低优先级", priority: 2, hasDeadline: true, due: day));
        vm.Add(Task("高优先级", priority: 0, hasDeadline: true, due: day));
        vm.Add(Task("中优先级", priority: 1, hasDeadline: true, due: day));
        vm.Add(Task("已完成的", priority: 0, done: true, hasDeadline: true, due: day));

        var data = Call(core, "tasks.calendar", new { month = DateTime.Today.ToString("yyyy-MM") });
        var d = data.GetProperty("days").EnumerateArray()
            .Single(x => x.GetProperty("dayKey").GetInt64() == Key(day));

        var titles = d.GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("task").GetProperty("title").GetString()!)
            .ToList();

        // 未完成在前 → 优先级高在前 → 标题。
        Assert.Equal(new[] { "高优先级", "中优先级", "低优先级", "已完成的" }, titles.ToArray());
    }

    [Fact]
    public void Calendar_Summary_CountsPendingAndOverdue()
    {
        var (core, temp, vm) = BuildCore();
        using var _t = temp;

        vm.Add(Task("待办一"));
        vm.Add(Task("待办二"));
        vm.Add(Task("逾期的", hasDeadline: true, due: DateTime.Today.AddHours(-2)));
        vm.Add(Task("做完了", done: true));

        var data = Call(core, "tasks.calendar", new { month = DateTime.Today.ToString("yyyy-MM") });
        var summary = data.GetProperty("summary");

        Assert.Equal(3, summary.GetProperty("pending").GetInt32());
        Assert.Equal(1, summary.GetProperty("overdue").GetInt32());
    }

    /// <summary>
    /// 泳道：同一条跨天任务在它经过的每一天都要拿到同一个道号。
    ///
    /// 这条性质是「跨天的条能连成一条直线」的前提——横条是逐格画的，
    /// 道号一变，它就在格与格之间上下跳，看着像被拆成了好几段。
    /// </summary>
    [Fact]
    public void Calendar_MultiDayBar_KeepsTheSameLane_OnEveryDayItSpans()
    {
        var (core, temp, vm) = BuildCore();
        using var _t = temp;

        var monthStart = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        // A：4 → 9（6 天）；B：6 → 11（5 天）——两者在 6~9 日重叠。
        vm.Add(Task("A", hasDeadline: true, start: monthStart.AddDays(4), due: monthStart.AddDays(9)));
        vm.Add(Task("B", hasDeadline: true, start: monthStart.AddDays(6), due: monthStart.AddDays(11)));

        var data = Call(core, "tasks.calendar", new { month = DateTime.Today.ToString("yyyy-MM") });
        var days = data.GetProperty("days").EnumerateArray().ToList();

        // 每根条在它出现的每一天，道号都得一样。
        var lanesByTitle = new Dictionary<string, HashSet<int>>();
        foreach (var d in days)
        {
            foreach (var bar in d.GetProperty("bars").EnumerateArray())
            {
                var title = bar.GetProperty("task").GetProperty("title").GetString()!;
                var lane = bar.GetProperty("lane").GetInt32();
                if (!lanesByTitle.TryGetValue(title, out var set))
                {
                    set = new HashSet<int>();
                    lanesByTitle[title] = set;
                }
                set.Add(lane);
            }
        }

        // 两条都出现在格子里（各 5~6 天）。
        Assert.Equal(2, lanesByTitle.Count);
        foreach (var (title, lanes) in lanesByTitle)
        {
            Assert.True(lanes.Count == 1, $"{title} 的道号不固定：{string.Join(",", lanes)}");
        }
        // 重叠的两条分到不同的道。
        Assert.NotEqual(lanesByTitle["A"].Single(), lanesByTitle["B"].Single());
        // 用了几条道。
        Assert.Equal(2, data.GetProperty("laneCount").GetInt32());
    }

    /// <summary>
    /// 不重叠的跨天任务应该共用一条道——否则会凭空多出空行，
    /// 把月格里的横条区撑得很高。
    /// </summary>
    [Fact]
    public void Calendar_NonOverlappingBars_ShareTheSameLane()
    {
        var (core, temp, vm) = BuildCore();
        using var _t = temp;

        var monthStart = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        vm.Add(Task("C", hasDeadline: true, start: monthStart.AddDays(2), due: monthStart.AddDays(4)));
        vm.Add(Task("D", hasDeadline: true, start: monthStart.AddDays(10), due: monthStart.AddDays(12)));

        var data = Call(core, "tasks.calendar", new { month = DateTime.Today.ToString("yyyy-MM") });
        var lanes = data.GetProperty("days").EnumerateArray()
            .SelectMany(d => d.GetProperty("bars").EnumerateArray())
            .Select(b => b.GetProperty("lane").GetInt32())
            .Distinct()
            .ToList();

        Assert.Single(lanes);
        Assert.Equal(1, data.GetProperty("laneCount").GetInt32());
    }

    [Fact]
    public void Gantt_Rows_UseDayOffsetsFromTheWindowStart()
    {
        var (core, temp, vm) = BuildCore();
        using var _t = temp;

        var baseDay = DateTime.Today;
        // 有截止时间：起点 = 起始时间，终点 = 截止时间。
        vm.Add(Task("有期限的", hasDeadline: true,
                    start: baseDay.AddDays(2), due: baseDay.AddDays(5)));
        // 没有截止时间：只在开始那天画一个小方点。
        vm.Add(Task("没期限的", start: baseDay.AddDays(3)));

        var from = LocalDate.DayKey(baseDay);
        var to = LocalDate.DayKey(baseDay.AddDays(13));
        var data = Call(core, "tasks.gantt", new { from, to });

        var rows = data.GetProperty("groups").EnumerateArray()
            .SelectMany(g => g.GetProperty("rows").EnumerateArray())
            .ToList();

        var bar = rows.Single(r => r.GetProperty("task").GetProperty("title").GetString() == "有期限的");
        Assert.Equal(2, bar.GetProperty("from").GetInt32());
        Assert.Equal(5, bar.GetProperty("to").GetInt32());
        Assert.False(bar.GetProperty("isPoint").GetBoolean());

        var point = rows.Single(r => r.GetProperty("task").GetProperty("title").GetString() == "没期限的");
        Assert.Equal(3, point.GetProperty("from").GetInt32());
        Assert.Equal(3, point.GetProperty("to").GetInt32());
        Assert.True(point.GetProperty("isPoint").GetBoolean());
    }

    [Fact]
    public void Gantt_ExcludesTasksOutsideTheWindow()
    {
        var (core, temp, vm) = BuildCore();
        using var _t = temp;

        var baseDay = DateTime.Today;
        vm.Add(Task("窗内", hasDeadline: true, due: baseDay.AddDays(3)));
        vm.Add(Task("窗外", hasDeadline: true, due: baseDay.AddDays(40)));

        var from = LocalDate.DayKey(baseDay);
        var to = LocalDate.DayKey(baseDay.AddDays(13));
        var data = Call(core, "tasks.gantt", new { from, to });

        var titles = data.GetProperty("groups").EnumerateArray()
            .SelectMany(g => g.GetProperty("rows").EnumerateArray())
            .Select(r => r.GetProperty("task").GetProperty("title").GetString()!)
            .ToList();

        Assert.Equal(new[] { "窗内" }, titles.ToArray());
    }

    [Fact]
    public void Gantt_GroupsFollowTheGlobalCategoryOrder()
    {
        var (core, temp, vm) = BuildCore();
        using var _t = temp;

        var baseDay = DateTime.Today;
        // 故意按「个人 → 学习 → 工作」的顺序添加，输出仍要按全局分类表排。
        vm.Add(Task("个人的", category: "个人", hasDeadline: true, due: baseDay.AddDays(1)));
        vm.Add(Task("学习的", category: "学习", hasDeadline: true, due: baseDay.AddDays(2)));
        vm.Add(Task("工作的", category: "工作", hasDeadline: true, due: baseDay.AddDays(3)));

        var from = LocalDate.DayKey(baseDay);
        var to = LocalDate.DayKey(baseDay.AddDays(13));
        var data = Call(core, "tasks.gantt", new { from, to });

        var categories = data.GetProperty("groups").EnumerateArray()
            .Select(g => g.GetProperty("category").GetString()!)
            .ToList();

        Assert.Equal(new[] { "工作", "学习", "个人" }, categories.ToArray());
    }
}
