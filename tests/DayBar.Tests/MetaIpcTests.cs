using System.Text.Json;
using DayBar.Agent;
using DayBar.Services;

namespace DayBar.Tests;

/// <summary>
/// agent 的 <c>meta.get</c> 命令测试：全局业务常量（分类、优先级文案、本周边界）。
///
/// 这些常量以前在 Swift 侧散落着 5 份分类数组、3 份 priorityName，
/// 改一次要改 8 个地方。现在唯一来源是 Core 的 DayBarMeta，
/// agent 通过 meta.get 下发给客户端——这里守住「下发的内容与 Core 一致」。
/// </summary>
public class MetaIpcTests
{
    private static (AgentCore core, TempDirectory temp) BuildCore()
    {
        var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        var vm = new MainViewModel(store);
        var sync = new SyncService(new SyncStore(store), store);
        var widget = new WidgetBridge(() => new List<TaskGroupDTO>(), _ => { });
        var core = new AgentCore(store, vm, sync, null!, widget);
        return (core, temp);
    }

    [Fact]
    public void MetaGet_Returns_TheSameCategoriesAndPriorityNames_AsCore()
    {
        var (core, temp) = BuildCore();
        using var _t = temp;

        var resp = core.Dispatch(new IpcRequest { Id = 1, Cmd = "meta.get" });
        Assert.True(resp.Ok, resp.Error);

        var doc = JsonDocument.Parse(resp.Data!.Value.GetRawText());
        var root = doc.RootElement;

        var categories = root.GetProperty("categories").EnumerateArray().Select(e => e.GetString()!).ToList();
        var priorityNames = root.GetProperty("priorityNames").EnumerateArray().Select(e => e.GetString()!).ToList();

        Assert.Equal(DayBarMeta.Categories.ToList(), categories);
        Assert.Equal(DayBarMeta.PriorityNames.ToList(), priorityNames);
    }

    [Fact]
    public void MetaGet_Reports_Today_And_TheWeekBoundaries()
    {
        var (core, temp) = BuildCore();
        using var _t = temp;

        var resp = core.Dispatch(new IpcRequest { Id = 1, Cmd = "meta.get" });
        Assert.True(resp.Ok, resp.Error);

        var root = JsonDocument.Parse(resp.Data!.Value.GetRawText()).RootElement;

        Assert.Equal(DateTime.Today.ToString("yyyy-MM-dd"), root.GetProperty("today").GetString());
        Assert.Equal(DayBarMeta.WeekStart.ToString("yyyy-MM-dd"), root.GetProperty("weekStart").GetString());
        Assert.Equal(DayBarMeta.WeekEnd.ToString("yyyy-MM-dd"), root.GetProperty("weekEnd").GetString());
        // 本周是周一到周日，7 天
        Assert.Equal(7, (DayBarMeta.WeekEnd - DayBarMeta.WeekStart).Days + 1);
        // 边界必须包住今天
        Assert.True(DayBarMeta.WeekStart <= DateTime.Today && DateTime.Today <= DayBarMeta.WeekEnd);
    }

    /// <summary>
    /// meta.get 要报告 agent 的启动时刻：主程序靠它发现「后台跑的还是旧版本」。
    ///
    /// 少了这个字段，升级之后就会变成「界面是新的、后台是旧的」——
    /// 改了功能却看不到效果，因为真正干活的还是上一个构建。
    /// </summary>
    [Fact]
    public void MetaGet_Reports_TheAgentStartTime()
    {
        var (core, temp) = BuildCore();
        using var _t = temp;

        var resp = core.Dispatch(new IpcRequest { Id = 1, Cmd = "meta.get" });
        Assert.True(resp.Ok, resp.Error);

        var root = JsonDocument.Parse(resp.Data!.Value.GetRawText()).RootElement;

        Assert.True(root.TryGetProperty("startedAt", out var startedAt));
        var ms = startedAt.GetInt64();
        Assert.True(ms > 0, "startedAt 必须是正的 epoch 毫秒");
        // 启动时刻不能是未来，也不能早于进程刚起来（允许 5 分钟的时钟误差）
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Assert.True(ms <= now + 60_000, $"startedAt={ms} 不该在未来（now={now}）");
        Assert.True(ms > now - 5 * 60_000, $"startedAt={ms} 离现在太远了");
    }
}
