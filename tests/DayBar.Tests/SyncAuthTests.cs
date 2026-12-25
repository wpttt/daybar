using DayBar.Services;

namespace DayBar.Tests;

/// <summary>
/// 登录过期（token 被服务器拒了）的处理。
///
/// 要守住两件事：
///   1. 状态要说清楚是「登录已过期」，不是没头没脑的「出错」——
///      一般错误等一会儿自己会好，登录过期必须用户重新登录；
///   2. **不能把同步循环打死**。
///
/// 旧行为：服务器回 401 之后循环直接 break，而「正在运行」的标记没清掉，
/// 于是重新登录也起不来同步（StartLoop 以为「还在跑」），状态永远停在
/// 「出错 / 登录已过期」——表现就是「任务其实早就同步上去了，
/// 设置页却一直报登录过期」。
/// </summary>
public class SyncAuthTests
{
    /// <summary>一个只会回 401 的假服务器（可以随时切成正常）。</summary>
    private sealed class Server : IDisposable
    {
        private readonly MiniHttpServer _http;
        private int _requests;

        public Server(bool healthy, bool tokenExpired = false)
        {
            _http = new MiniHttpServer((method, target, body) =>
            {
                lock (this)
                { _requests++; }
                if (target.StartsWith("/auth/", StringComparison.Ordinal))
                    return (200, AuthJson(tokenExpired));
                if (!Healthy)
                    return (401, "{\"error\":\"unauthorized\"}");
                if (target.StartsWith("/sync/pull", StringComparison.Ordinal))
                    return (200, "{\"cursor\":0,\"final\":true,\"changes\":[]}");
                if (target.StartsWith("/sync/push", StringComparison.Ordinal))
                    return (200, "{\"results\":[]}");
                return (404, "{\"error\":\"not_found\"}");
            });
            Healthy = healthy;
        }

        /// <summary>服务器是否放行（false = 一律 401）。</summary>
        public bool Healthy { get; set; }

        public string Url => _http.Url;

        /// <summary>收到过多少个请求（用来确认循环还活着）。</summary>
        public int Requests { get { lock (this) return _requests; } }

        public void Dispose() => _http.Dispose();

        private static string AuthJson(bool tokenExpired)
        {
            var exp = tokenExpired
                ? DateTimeOffset.UtcNow.AddMinutes(-1)
                : DateTimeOffset.UtcNow.AddDays(90);
            return "{\"user_id\":\"u1\",\"email\":\"user@example.com\",\"display_name\":\"测试\","
                + "\"token\":\"tok\",\"expires_at\":" + exp.ToUnixTimeSeconds() + "}";
        }
    }

    [Fact]
    public async Task TokenExpiredHere_ReportsLoginExpired_WithoutHittingTheServer()
    {
        using var server = new Server(healthy: false, tokenExpired: true);
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        var sync = new SyncService(new SyncStore(store), store);
        // 这条用例直接调 SyncNowAsync，不需要后台循环。
        sync.BackgroundSyncEnabled = false;

        var reg = await sync.RegisterAsync(server.Url, "user@example.com", "password123", null, null);
        Assert.True(reg.Success, reg.Error);
        var before = server.Requests;

        await Assert.ThrowsAnyAsync<Exception>(() => sync.SyncNowAsync());

        // 本机一眼看出 token 过期：状态与提示都要写清楚「登录已过期」。
        Assert.True(sync.AuthExpired);
        Assert.Equal("登录已过期", sync.LastError);
        Assert.Equal(SyncStatus.Error, sync.Status);
        // token 本机就过期了，不该再白发一轮请求。
        Assert.Equal(before, server.Requests);

        sync.Dispose();
    }

    [Fact]
    public async Task ServerRejectsTheToken_KeepsTheLoopAlive_SoItCanRecoverLater()
    {
        using var server = new Server(healthy: false);
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        var sync = new SyncService(new SyncStore(store), store);
        // 后台循环开着：这条用例要验的正是「循环被打死后起不来」。
        sync.BackgroundSyncEnabled = true;

        var reg = await sync.RegisterAsync(server.Url, "user@example.com", "password123", null, null);
        Assert.True(reg.Success, reg.Error);

        // 服务器一直回 401 → 状态变成「出错 / 登录已过期」。
        await WaitUntil(() => sync.AuthExpired, TimeSpan.FromSeconds(15));
        Assert.True(sync.AuthExpired);
        Assert.Equal("登录已过期", sync.LastError);
        Assert.Equal(SyncStatus.Error, sync.Status);

        // 服务器恢复正常后，「立即同步」要能把循环叫醒并恢复同步。
        // 旧行为：循环已经退出，这里点了没反应，状态永远卡在「出错」。
        server.Healthy = true;
        sync.RequestNow();
        await WaitUntil(() => sync.Status == SyncStatus.Idle && !sync.AuthExpired,
            TimeSpan.FromSeconds(20));

        Assert.Equal(SyncStatus.Idle, sync.Status);
        Assert.False(sync.AuthExpired);
        Assert.Null(sync.LastError);

        sync.Dispose();
    }

    [Fact]
    public async Task ReLogin_ClearsTheOldErrorText()
    {
        using var server = new Server(healthy: false);
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        var sync = new SyncService(new SyncStore(store), store);
        sync.BackgroundSyncEnabled = false;

        await sync.RegisterAsync(server.Url, "user@example.com", "password123", null, null);
        await Assert.ThrowsAnyAsync<Exception>(() => sync.SyncNowAsync());
        Assert.Equal("登录已过期", sync.LastError);

        // 重新登录 = 上一条「登录已过期」的提示作废，
        // 否则设置页会一边显示新会话的状态、一边挂着上一次的红色报错。
        server.Healthy = true;
        var reg = await sync.RegisterAsync(server.Url, "user@example.com", "password123", null, null);
        Assert.True(reg.Success, reg.Error);
        Assert.Null(sync.LastError);
        Assert.False(sync.AuthExpired);

        sync.Dispose();
    }

    /// <summary>等条件成立（最多等 timeout）。</summary>
    private static async Task WaitUntil(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
                return;
            await Task.Delay(100);
        }
    }
}
