using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace DayBar.Services;

/// <summary>同步引擎对外事件（UI 订阅显示状态与冲突；均在后台线程触发，UI 需自行调度）。</summary>
public class SyncEvents
{
    /// <summary>状态变化：Disabled/Idle/Syncing/Offline/Error。</summary>
    public event Action<SyncStatus>? StatusChanged;
    /// <summary>拉取/冲突落地后数据已变（UI 重新加载列表与设置）。</summary>
    public event Action? DataChanged;
    /// <summary>新冲突归档（entity, entityId, reason）。</summary>
    public event Action<string, string, string>? ConflictOccurred;

    /// <summary>最近一次广播的状态（设置页静态展示用）。</summary>
    public SyncStatus Last { get; internal set; } = SyncStatus.Disabled;

    internal void RaiseStatus(SyncStatus s) { Last = s; StatusChanged?.Invoke(s); }
    internal void RaiseDataChanged() => DataChanged?.Invoke();
    internal void RaiseConflict(string entity, string id, string reason) => ConflictOccurred?.Invoke(entity, id, reason);
}

public class SyncService : IDisposable
{
    private const int PullIntervalMs = 30_000;   // 常规同步周期
    private const int MaxBackoffMs = 300_000;    // 失败退避上限（5 分钟）
    private const int MaxEntitiesPerBatch = 50;  // 服务端 MAX_OPS=100，折叠后留余量

    private readonly HttpClient _http;
    private readonly SyncStore _sync;
    private readonly Store _store;
    private readonly SyncEvents _events = new();

    private CancellationTokenSource? _cts;
    private Task? _loop;
    private readonly object _gate = new();
    /// <summary>同步循环的代数：旧循环收尾时若发现代数变了，就别去动新一代的状态。</summary>
    private int _generation;
    private string _token = "";
    private string _serverUrl = "";
    private DateTime _tokenExpires = DateTime.MinValue;
    private bool _running;
    private volatile bool _syncRequested;
    /// <summary>防止后台循环与「立即同步」并发推拉同一批数据。</summary>
    private readonly SemaphoreSlim _syncGate = new(1, 1);

    public SyncEvents Events => _events;

    /// <summary>当前同步状态（最近一次广播值）。</summary>
    public SyncStatus Status => _events.Last;

    /// <summary>最近一次成功同步的时刻（未同步过为 null）。</summary>
    public DateTime? LastSyncAt { get; private set; }

    /// <summary>最近一次同步失败的原因（成功时清空）。</summary>
    public string? LastError { get; private set; }

    /// <summary>
    /// 最近一次失败是不是「登录已过期」（需要用户重新登录）。
    ///
    /// 单独标出来是因为它和一般错误不一样：一般错误等一会儿自己会好，
    /// 登录过期必须用户重新登录，界面只说「出错」会让人以为是程序坏了。
    /// </summary>
    public bool AuthExpired { get; private set; }

    /// <summary>待推送的本地操作数（outbox 积压量）。</summary>
    public int PendingOps() => _sync.OutboxCount();
    /// <summary>已登录账号的邮箱（未登录为空）。</summary>
    public string AccountEmail => _sync.LoadAccount()?.Email ?? "";
    /// <summary>上次登录用的服务器地址（登录窗预填用）。</summary>
    public string? SavedServerUrl() => _sync.LoadMeta().ServerUrl;
    public int ConflictsCount() => _sync.ConflictsCount();
    public List<SyncConflictRow> ListConflicts() => _sync.ListConflicts();
    public void ClearConflicts() => _sync.ClearConflicts();

    public SyncService(SyncStore sync, Store store)
    {
        _sync = sync;
        _store = store;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
    }

    /* ---------------- 账号与会话 ---------------- */

    /// <summary>
    /// 是否处于「已登录且会话可用」状态。
    ///
    /// 只看账号行是不够的：token 过期时账号行还在（邮箱还在，好让界面显示是谁），
    /// 但会话已经不能用了 —— 这时候界面必须给「登录」按钮，而不是
    /// 「立即同步 / 退出登录」——否则用户看到「登录已过期」却没法重新登录。
    /// </summary>
    public bool IsLoggedIn => _sync.LoadAccount() is not null && !string.IsNullOrEmpty(_token);

    /// <summary>注册（邮箱、密码、可选昵称与邀请码）。成功即视为登录并启动同步。</summary>
    public async Task<AuthResult> RegisterAsync(string serverUrl, string email, string password, string? displayName, string? inviteCode, CancellationToken ct = default)
    {
        var url = NormalizeBaseUrl(serverUrl);
        var body = new Dictionary<string, object?>
        {
            ["email"] = email.Trim().ToLowerInvariant(),
            ["password"] = password,
        };
        if (!string.IsNullOrEmpty(displayName))
            body["display_name"] = displayName.Trim();
        if (!string.IsNullOrEmpty(inviteCode))
            body["invite_code"] = inviteCode.Trim();

        var res = await TryPostJsonAsync(url + "/auth/register", body, token: null, ct);
        if (res.Exception is not null)
            return AuthResult.NetworkFail(res.Exception);
        if (!res.Response!.Ok)
            return AuthResult.Fail(res.Response.Error ?? $"HTTP {(int)res.Response.Status}", res.Response.Status);

        SaveSession(url, res.Response.Json);
        StartLoop();
        return AuthResult.Ok();
    }

    /// <summary>登录并启动同步循环。</summary>
    public async Task<AuthResult> LoginAsync(string serverUrl, string email, string password, CancellationToken ct = default)
    {
        var url = NormalizeBaseUrl(serverUrl);
        var body = new Dictionary<string, object?>
        {
            ["email"] = email.Trim().ToLowerInvariant(),
            ["password"] = password,
        };
        var res = await TryPostJsonAsync(url + "/auth/login", body, token: null, ct);
        if (res.Exception is not null)
            return AuthResult.NetworkFail(res.Exception);
        if (!res.Response!.Ok)
            return AuthResult.Fail(res.Response.Error ?? $"HTTP {(int)res.Response.Status}", res.Response.Status);

        SaveSession(url, res.Response.Json);
        StartLoop();
        return AuthResult.Ok();
    }

    private void SaveSession(string url, JsonDocument json)
    {
        var root = json.RootElement;
        var userId = root.GetProperty("user_id").GetString() ?? "";
        var email = root.GetProperty("email").GetString() ?? "";
        var name = root.GetProperty("display_name").GetString() ?? "";
        var token = root.GetProperty("token").GetString() ?? "";
        var exp = root.GetProperty("expires_at").GetInt64();

        // 换账号（含登出后再登另一账号）：旧账号的待推队列与版本状态作废，
        // 否则会把 A 的数据推到 B，或拿着 A 的 base_version 去推 B 的实体。
        var lastUserId = _sync.LoadLastUserId();
        if (!string.IsNullOrEmpty(lastUserId) && lastUserId != userId)
        {
            // 1) 旧账号未推送的本地修改先归档（可找回），不能静默丢弃。
            var archived = _sync.ArchiveAllPending("account-switch");
            // 2) 旧账号的本地业务数据连同同步状态一起清空。只清 sync_state/outbox 是不够的：
            //    那些行会以「从未同步」（版本 0）被 EnqueueBootstrap 引导上传到新账号（跨账号泄露）。
            _store.WipeForAccountSwitch();
            _sync.SaveCursor(0);
            if (archived > 0)
                _events.RaiseConflict("account", lastUserId, $"account-switch: {archived} 条未推送修改已归档");
            // 3) 通知界面重读（任务与账号级设置已清空）。
            _events.RaiseDataChanged();
        }
        _sync.SaveLastUserId(userId);

        _token = token;
        _serverUrl = url;
        _tokenExpires = DateTimeOffset.FromUnixTimeSeconds(exp).LocalDateTime;

        _sync.SaveServerUrl(url);
        _sync.SaveAccount(new SyncAccount
        {
            UserId = userId,
            Email = email,
            DisplayName = name,
            Token = token,
            ExpiresAt = exp,
        });

        // 重新登录 = 旧的那条「登录已过期」提示作废。
        // 不清的话，设置页会一边显示新会话的状态、一边挂着上一次的红色报错。
        LastError = null;
        AuthExpired = false;
        // 新 token 立刻生效：把后台循环叫醒，别等它自己退避到下一轮。
        RequestSoon();
    }

    public async Task LogoutAsync()
    {
        await StopLoopAsync();
        // 登出不清业务数据与 lastUserId：同账号再登录时待推修改仍可续传；
        // 换账号的清理由 SaveSession 的对比逻辑负责。
        var account = _sync.LoadAccount();
        if (account is not null && !string.IsNullOrEmpty(account.UserId))
            _sync.SaveLastUserId(account.UserId);
        _sync.ClearAccount();
        _token = "";
        _serverUrl = "";
        _tokenExpires = DateTime.MinValue;
        _events.RaiseStatus(SyncStatus.Disabled);
    }

    /// <summary>应用启动时恢复会话（token 未过期则直接进入同步循环）。</summary>
    public void ResumeSession()
    {
        var account = _sync.LoadAccount();
        if (account is null || string.IsNullOrEmpty(account.Token))
        {
            _events.RaiseStatus(SyncStatus.Disabled);
            return;
        }
        var meta = _sync.LoadMeta();
        _token = account.Token;
        _serverUrl = meta.ServerUrl ?? "";
        _tokenExpires = DateTimeOffset.FromUnixTimeSeconds(account.ExpiresAt).LocalDateTime;
        if (string.IsNullOrEmpty(_serverUrl))
        {
            // 服务器信息缺失：没法同步，也不该反复去请求（会一直 401）。
            _token = "";
            _tokenExpires = DateTime.MinValue;
            _events.RaiseStatus(SyncStatus.Disabled);
            return;
        }
        if (account.ExpiresAt <= DateTimeOffset.Now.ToUnixTimeSeconds())
        {
            // token 已过期：需要用户重新登录。不进循环，免得反复 401；
            // 但状态要说清楚是「登录过期」，不是「出错」—— 否则用户以为程序坏了。
            _token = "";
            _tokenExpires = DateTime.MinValue;
            LastError = "登录已过期";
            AuthExpired = true;
            _events.RaiseStatus(SyncStatus.Error);
            return;
        }
        StartLoop();
    }

    /* ---------------- 同步循环 ---------------- */

    /// <summary>
    /// 是否允许后台自动同步循环（默认开）。
    ///
    /// 协议层测试需要「每一轮同步都由测试显式驱动」：后台循环会在测试的断言之间
    /// 抢跑，把本该处于离线状态的待推编辑推上服务器（例如 B 还没推送的编辑先到了
    /// 服务器，服务器版本被推进，A 的删除 op 随即因 base_version 过期被判冲突）。
    /// 那种结果取决于线程调度顺序，同一份代码会时红时绿 —— 协议断言不能建立在
    /// 「谁的请求先到服务器」之上。仅测试置 false（见 DayBar.Tests.SyncTests）。
    /// </summary>
    internal bool BackgroundSyncEnabled { get; set; } = true;

    public void StartLoop()
    {
        lock (_gate)
        {
            if (_running || !BackgroundSyncEnabled)
                return;
            _running = true;
            var gen = ++_generation;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _loop = Task.Run(() => SyncLoop(ct, gen));
        }
    }

    private void StopLoop()
    {
        Task? loop;
        lock (_gate)
        {
            if (!_running)
                return;
            _running = false;
            _cts?.Cancel();
            loop = _loop;
        }
        try
        { loop?.Wait(TimeSpan.FromSeconds(3)); }
        catch (AggregateException) { /* 取消中 */ }
    }

    /// <summary>异步停止循环（UI 线程调用LogoutAsync时避免卡顿）。</summary>
    private async Task StopLoopAsync()
    {
        Task? loop;
        lock (_gate)
        {
            if (!_running)
                return;
            _running = false;
            _cts?.Cancel();
            loop = _loop;
        }
        if (loop is null)
            return;
        await Task.WhenAny(loop, Task.Delay(TimeSpan.FromSeconds(3)));
    }

    private async Task SyncLoop(CancellationToken ct, int gen)
    {
        try
        {
            _events.RaiseStatus(SyncStatus.Idle);
            var backoff = PullIntervalMs;
            while (!ct.IsCancellationRequested && !string.IsNullOrEmpty(_token))
            {
                _syncRequested = false;
                var ok = false;
                try
                {
                    await SyncNowAsync(ct);
                    ok = true;
                    LastSyncAt = DateTime.Now;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (AuthExpiredException)
                {
                    // 登录过期：**不退出循环**，退避后重试。
                    //
                    // 以前这里直接 break，循环一死就再也起不来：
                    // 状态永远停在「出错 / 登录已过期」，用户重新登录也救不回来
                    // （旧循环退出时没把「正在运行」标记清掉，StartLoop 直接返回）。
                    // 表现就是「任务其实已经同步上去了，设置页却一直报登录过期」。
                    //
                    // 现在留在循环里：用户重新登录换了 token，下一轮自动恢复；
                    // 还没登录的话，退避到 5 分钟一次，不会把服务器打爆。
                }
                catch (Exception ex)
                {
                    Log.Err("SyncLoop", ex); // Offline/Error 已由 SyncNowAsync 按异常类型设置
                }

                var wait = ok ? PullIntervalMs : backoff;
                if (!ok)
                    backoff = Math.Min(backoff * 2, MaxBackoffMs);
                if (!await WaitAsync(wait, ct))
                    break;
            }
        }
        finally
        {
            lock (_gate)
            {
                // 只清理自己这一代：中途若已被重新启动过（代数变了），
                // 别把新循环的状态抹掉。
                if (gen == _generation)
                {
                    // 循环退出后必须把「正在运行」清掉：不清的话 StartLoop 会认为
                    // 「还在跑」而直接返回，之后再也没法重新启动同步。
                    _running = false;
                    _loop = null;
                    _cts = null;
                }
            }
        }
    }

    /// <summary>分片等待：RequestSoon() 可提前唤醒，取消返回 false。</summary>
    private async Task<bool> WaitAsync(int ms, CancellationToken ct)
    {
        var deadline = Environment.TickCount64 + ms;
        while (true)
        {
            var remain = (int)Math.Min(deadline - Environment.TickCount64, 1000);
            if (remain <= 0 || _syncRequested)
                return true;
            try
            { await Task.Delay(remain, ct); }
            catch (OperationCanceledException) { return false; }
        }
    }

    /// <summary>本地写入后请求尽快同步（等待循环的 1 秒粒度天然合并抖动）。</summary>
    public void RequestSoon() => _syncRequested = true;

    /// <summary>
    /// 「立即同步」：把后台循环叫醒；循环已经退出（取消过 / 重新登录过）就重新拉起。
    ///
    /// 和 <see cref="RequestSoon"/> 的区别：那个只是「下次循环捎带一下」，
    /// 这个必须保证**现在**就有一轮同步在跑——用户点了按钮就该看到反应。
    /// </summary>
    public void RequestNow()
    {
        _syncRequested = true;
        StartLoop();
    }

    /// <summary>单周期：push（逐批确认）→ pull（应用变更并推进游标）；首次同步先拉后推。</summary>
    public async Task SyncNowAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(_token) || string.IsNullOrEmpty(_serverUrl))
            throw new InvalidOperationException("未登录或未配置服务器。");

        await _syncGate.WaitAsync(ct);
        try
        {
            // token 在本机看来已过期：和服务器回 401 一视同仁（状态 + 提示）。
            // 这个检查以前放在 try 外面，抛出去时状态纹丝不动——
            // 界面只看到一个没有解释的「出错」。
            if (_tokenExpires <= DateTime.Now)
                throw new AuthExpiredException();

            _events.RaiseStatus(SyncStatus.Syncing);
            // 首次同步（cursor==0）：先拉 → 引导登记 → 推。本地旧数据若直推（base=0）会撞服务器
            // 已存在实体被判冲突归档；先拉可让已在服务器的实体拿到当前版本再推（服务器胜出），
            // 从未上过服务器的本地实体则由引导登记补进 outbox（见 EnqueueBootstrap）。
            if (_sync.LoadMeta().Cursor == 0)
            {
                await PullApplyAsync(ct);
                EnqueueBootstrap();
                await PushAllAsync(ct);
            }
            else
            {
                await PushAllAsync(ct);
                await PullApplyAsync(ct);
            }
            LastError = null;
            AuthExpired = false;
            _events.RaiseStatus(SyncStatus.Idle);
        }
        catch (AuthExpiredException ex)
        {
            LastError = ex.Message;
            AuthExpired = true;
            _events.RaiseStatus(SyncStatus.Error);
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            LastError = ex.Message;
            _events.RaiseStatus(SyncStatus.Offline);
            throw;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            if (_events.Last == SyncStatus.Syncing)
                _events.RaiseStatus(SyncStatus.Error);
            throw;
        }
        finally
        {
            _syncGate.Release();
        }
    }

    /* ---------------- 推送 ---------------- */

    /// <summary>首次同步的引导上传：把「从未上过服务器」的本地实体（sync_state 无版本且无待推
    /// 操作）补登记进 outbox。覆盖 3.7→4.0 升级前的存量数据——旧版本写入没有 outbox 记录，
    /// 不补登记就永远不会上传。放在首次 pull 之后执行：已在服务器的实体由此拿到正确
    /// base_version，不至于把旧数据直推成冲突归档。CreatedAt 记快照时间而非入队时间，
    /// 配合 outbox 按 created_at 折叠，保证快照之后发生的本地编辑永远胜过引导快照。</summary>
    private void EnqueueBootstrap()
    {
        var snapshotAt = DateTime.Now;
        foreach (var t in _store.LoadTasks())
        {
            // 还没被用户碰过的示例任务不是用户的数据：只存在本机、只为让用户看到界面能干什么，
            // 引导登记不能把它推上云端（否则另一台设备登录后会被塞进 7 条测试任务）。
            // 用户亲手改过的示例任务已经转正（is_sample=0），照常登记。
            if (t.IsSample)
                continue;
            var uid = t.Uid;
            if (string.IsNullOrEmpty(uid))
                continue;
            if (_sync.HasPendingOutbox("task", uid))
                continue;
            if (_store.GetEntityVersion("task", uid) != 0)
                continue;
            _sync.Enqueue(new OutboxOp
            {
                OpId = SyncJson.NewUid(),
                Entity = "task",
                EntityId = uid,
                Kind = "upsert",
                BaseVersion = 0,
                Payload = SyncJson.Serialize(SyncJson.ToDto(t)),
                CreatedAt = snapshotAt,
            });
        }
        foreach (var pair in _store.LoadSettings())
        {
            if (!SyncJson.AccountLevelSettings.Contains(pair.Key))
                continue;
            if (_sync.HasPendingOutbox("setting", pair.Key))
                continue;
            if (_store.GetEntityVersion("setting", pair.Key) != 0)
                continue;
            _sync.Enqueue(new OutboxOp
            {
                OpId = SyncJson.NewUid(),
                Entity = "setting",
                EntityId = pair.Key,
                Kind = "upsert",
                BaseVersion = 0,
                Payload = pair.Value,
                CreatedAt = snapshotAt,
            });
        }
    }

    private async Task PushAllAsync(CancellationToken ct)
    {
        for (var round = 0; round < 20; round++)
        {
            var ops = _sync.LoadOutboxCollapsed(MaxEntitiesPerBatch);
            if (ops.Count == 0)
                return;

            var results = await PushBatchAsync(ops, ct);
            var retryNeeded = false;
            var localChanged = false;

            foreach (var (op, r) in results)
            {
                switch (r.Status)
                {
                    case "ok":
                        // upsert 确认：记录服务端最新版本；delete 确认无需版本（本地行与 sync_state 已删）。
                        if (op.Kind == "upsert" && r.Version is long v)
                            _store.SetEntityVersion(op.Entity, op.EntityId, v);
                        // 只确认「不比这条新」的 outbox 行：推送飞行期间用户可能又编辑了同一实体，
                        // 那条更新的行必须保留（否则这次编辑被静默丢弃），并把它的 base_version
                        // 提到服务器刚返回的版本，避免下一轮被误判冲突。
                        long? newBase = op.Kind == "upsert" ? r.Version : 0;
                        _sync.AckOutboxEntity(op.Entity, op.EntityId, op.RowId, op.CreatedAtText, newBase);
                        break;

                    case "invalid":
                        // 服务端拒收（字段非法/超长）：终态。归档后丢弃，避免同批死循环。
                        _sync.ArchiveConflict(op.Entity, op.EntityId, op.Payload, null, "invalid: " + r.Detail);
                        _sync.AckOutboxEntity(op.Entity, op.EntityId, op.RowId, op.CreatedAtText, null);
                        _events.RaiseConflict(op.Entity, op.EntityId, "invalid: " + r.Detail);
                        break;

                    case "conflict":
                        // 服务器胜出：本地版本归档，服务器快照直接落地
                        //（该变更的 seq 已被游标越过，不能指望 pull 通道再带回来）。
                        ApplyConflict(op, r);
                        localChanged = true;
                        _events.RaiseConflict(op.Entity, op.EntityId, "conflict");
                        break;

                    case "retry":
                    default:
                        retryNeeded = true; // seq 冲突等瞬态：保留 outbox，稍后重试
                        break;
                }
            }

            if (retryNeeded)
            {
                await Task.Delay(2000, ct);
            }
            else if (_sync.OutboxCount() == 0)
            {
                if (localChanged)
                    _events.RaiseDataChanged();
                return;
            }
            // 其余情况：折叠超出单批上限或周期内新增操作 —— 继续下一轮
        }
    }

    /// <summary>conflict 结果落地：应用服务器快照（或接受服务器侧删除），本地内容归档进 sync_conflicts。</summary>
    private void ApplyConflict(OutboxOp op, PushOpResult r)
    {
        // 剩余（更新的）outbox 行的新 base_version：null = 不动（服务器版本未知）。
        long? newBase;
        if (r.ServerSnapshot is null)
        {
            // 服务器侧实体已不存在（他机删除/服务端重置）：接受删除，本地内容归档可找回。
            _store.ApplyServerDelete(op.Entity, op.EntityId);
            _sync.ArchiveConflict(op.Entity, op.EntityId, op.Payload, null, "server-deleted");
            newBase = 0; // 服务器已无该实体：后续本地编辑按 insert 推送
        }
        else
        {
            _sync.ArchiveConflict(op.Entity, op.EntityId, op.Payload, r.ServerSnapshot, "conflict");
            newBase = null;
            using var doc = JsonDocument.Parse(r.ServerSnapshot);
            var root = doc.RootElement; // {version, data}
            if (root.TryGetProperty("version", out var ve) && ve.ValueKind == JsonValueKind.Number
                && root.TryGetProperty("data", out var dataEl))
            {
                var version = ve.GetInt64();
                newBase = version;
                if (op.Entity == "task")
                {
                    var dto = SyncJson.FromElement<ServerTaskDto>(dataEl);
                    if (dto is not null)
                        _store.ApplyServerTask(op.EntityId, dto, version);
                }
                else if (dataEl.ValueKind == JsonValueKind.String)
                {
                    _store.ApplyServerSetting(op.EntityId, dataEl.GetString() ?? "", version);
                }
            }
        }
        _sync.AckOutboxEntity(op.Entity, op.EntityId, op.RowId, op.CreatedAtText, newBase);
    }

    private async Task<List<(OutboxOp op, PushOpResult result)>> PushBatchAsync(List<OutboxOp> ops, CancellationToken ct)
    {
        var body = new Dictionary<string, object?>
        {
            ["ops"] = ops.Select(o => new Dictionary<string, object?>
            {
                ["op_id"] = o.OpId,
                ["entity"] = o.Entity,
                ["entity_id"] = o.EntityId,
                ["kind"] = o.Kind,
                ["base_version"] = o.BaseVersion,
                ["payload"] = o.Payload is null ? null : (o.Entity == "setting"
                    ? o.Payload                         // setting：payload 即值的字符串（非 JSON 对象）
                    : JsonDocument.Parse(o.Payload).RootElement), // task：DTO 对象快照
            }).ToList(),
        };
        var res = await PostJsonAsync(_serverUrl + "/sync/push", body, _token, ct);
        if (!res.Ok)
        {
            if (res.Status == 401)
                throw new AuthExpiredException();
            throw new HttpRequestException($"push 失败：HTTP {res.Status} {res.Error}");
        }

        var list = new List<(OutboxOp, PushOpResult)>();
        var resultsEl = res.Json.RootElement.GetProperty("results");
        // per-op 结果与请求 ops 一一对应（服务端按顺序返回；幂等重放也保持顺序）。
        if (resultsEl.GetArrayLength() != ops.Count)
            throw new HttpRequestException("push 响应与请求 op 数不一致");
        for (var i = 0; i < ops.Count; i++)
        {
            var r = resultsEl[i];
            var status = r.TryGetProperty("status", out var se) && se.ValueKind == JsonValueKind.String ? se.GetString() : "";
            var detail = r.TryGetProperty("detail", out var de) && de.ValueKind == JsonValueKind.String ? de.GetString() : null;
            long? version = r.TryGetProperty("version", out var ve) && ve.ValueKind == JsonValueKind.Number ? ve.GetInt64() : null;
            // server 快照立即复制为原始文本，避免 JsonElement 脱离 JsonDocument 生命周期。
            string? serverSnapshot = null;
            if (r.TryGetProperty("server", out var sv) && sv.ValueKind == JsonValueKind.Object)
                serverSnapshot = sv.GetRawText();
            list.Add((ops[i], new PushOpResult(status ?? "", detail, version, serverSnapshot)));
        }
        return list;
    }

    private sealed class PushOpResult
    {
        public string Status { get; }
        public string? Detail { get; }
        public long? Version { get; }
        public string? ServerSnapshot { get; } // 原始 JSON 文本（{version,data}），null = 服务器侧已不存在

        public PushOpResult(string status, string? detail, long? version, string? serverSnapshot)
        {
            Status = status;
            Detail = detail;
            Version = version;
            ServerSnapshot = serverSnapshot;
        }
    }

    private sealed class AuthExpiredException : Exception
    {
        public AuthExpiredException() : base("登录已过期") { }
    }

    /* ---------------- 拉取与应用 ---------------- */

    private async Task PullApplyAsync(CancellationToken ct)
    {
        var appliedCount = 0;
        for (; ; )
        {
            var meta = _sync.LoadMeta();
            var url = $"{_serverUrl}/sync/pull?cursor={meta.Cursor}";
            var res = await GetJsonAsync(url, _token, ct);
            if (!res.Ok)
            {
                if (res.Status == 401)
                    throw new AuthExpiredException();
                throw new HttpRequestException($"pull 失败：HTTP {res.Status} {res.Error}");
            }

            var root = res.Json.RootElement;
            var final = root.GetProperty("final").GetBoolean();
            var nextCursor = root.GetProperty("cursor").GetInt64();
            var changes = root.GetProperty("changes");

            foreach (var ch in changes.EnumerateArray())
            {
                var entity = ch.GetProperty("entity").GetString() ?? "";
                var entityId = ch.GetProperty("entity_id").GetString() ?? "";
                var op = ch.GetProperty("op").GetString() ?? "";
                var seq = ch.GetProperty("seq").GetInt64();

                // 跳过规则：该实体存在未推送的本地操作时（自己的回声未确认，或本地有更新编辑），
                // 不用服务器内容覆盖本地 —— 后续推送会以冲突/确认路径收敛。
                // 注意 origin 无法区分“自己”与“他机”（都是客户端生成的 op_id），
                // 因此没有待决操作时一律应用：自己的回声内容等于本地现状（幂等），他机变更是真正的同步目的。
                if (!_sync.HasPendingOutbox(entity, entityId))
                    appliedCount += ApplyChange(entity, entityId, op, ch) ? 1 : 0;
                // 无论是否跳过应用，游标都推进（冲突路径已保证不丢数据）。
            }

            _sync.SaveCursor(nextCursor);
            if (final)
                break;
        }
        if (appliedCount > 0)
            _events.RaiseDataChanged();
    }

    /// <summary>把一条服务器变更落到本地（服务器胜出；跳过规则在上游）。返回是否实际应用。</summary>
    private bool ApplyChange(string entity, string entityId, string op, JsonElement ch)
    {
        if (op == "delete")
        {
            _store.ApplyServerDelete(entity, entityId);
            return true;
        }

        // upsert：payload = {"version":N,"data":{...}}（task）或 {"version":N,"data":"值"}（setting）。
        if (!ch.TryGetProperty("payload", out var payloadEl) || payloadEl.ValueKind != JsonValueKind.Object)
        {
            Log.Info($"sync: 变更 {entity}/{entityId} 缺少 payload，跳过");
            return false;
        }
        var version = payloadEl.TryGetProperty("version", out var ve) && ve.ValueKind == JsonValueKind.Number ? ve.GetInt64() : 0;
        if (!payloadEl.TryGetProperty("data", out var dataEl))
            return false;

        if (entity == "task")
        {
            var dto = SyncJson.FromElement<ServerTaskDto>(dataEl);
            if (dto is null)
            {
                Log.Info($"sync: 任务 {entityId} payload 无法解析，跳过");
                return false;
            }
            _store.ApplyServerTask(entityId, dto, version);
            return true;
        }
        if (entity == "setting" && dataEl.ValueKind == JsonValueKind.String)
        {
            _store.ApplyServerSetting(entityId, dataEl.GetString() ?? "", version);
            return true;
        }
        return false;
    }

    /* ---------------- HTTP 基础设施 ---------------- */

    private static string NormalizeBaseUrl(string url)
    {
        var u = url.Trim();
        if (!u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !u.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            u = "https://" + u;
        return u.TrimEnd('/');
    }

    private sealed class HttpResponse
    {
        public bool Ok { get; init; }
        public int Status { get; init; }
        public string? Error { get; init; }
        public JsonDocument Json { get; init; } = null!;
    }

    /// <summary>登录/注册用：网络异常不抛出而是带出，供 UI 友好提示。</summary>
    private readonly record struct TryResult(HttpResponse? Response, Exception? Exception);

    private async Task<TryResult> TryPostJsonAsync(string url, object? body, string? token, CancellationToken ct)
    {
        try
        { return new TryResult(await PostJsonAsync(url, body, token, ct), null); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return new TryResult(null, ex); }
    }

    private async Task<HttpResponse> GetJsonAsync(string url, string? token, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (token is not null)
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var resp = await _http.SendAsync(req, ct);
        return await ReadJsonAsync(resp, ct);
    }

    private async Task<HttpResponse> PostJsonAsync(string url, object? body, string? token, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url);
        if (token is not null)
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            req.Content = new StringContent(JsonSerializer.Serialize(body, SyncJsonOptions), Encoding.UTF8, "application/json");
        }
        using var resp = await _http.SendAsync(req, ct);
        return await ReadJsonAsync(resp, ct);
    }

    private async Task<HttpResponse> ReadJsonAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        var text = await resp.Content.ReadAsStringAsync(ct);
        JsonDocument doc;
        try
        { doc = JsonDocument.Parse(text); }
        catch { return new HttpResponse { Ok = false, Status = (int)resp.StatusCode, Error = "bad_json" }; }
        if (!resp.IsSuccessStatusCode)
        {
            var err = doc.RootElement.TryGetProperty("error", out var ee) && ee.ValueKind == JsonValueKind.String ? ee.GetString() : null;
            return new HttpResponse { Ok = false, Status = (int)resp.StatusCode, Error = err };
        }
        return new HttpResponse { Ok = true, Status = (int)resp.StatusCode, Json = doc };
    }

    private static readonly JsonSerializerOptions SyncJsonOptions = new()
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public void Dispose()
    {
        StopLoop();
        _http.Dispose();
    }
}

public class AuthResult
{
    public bool Success { get; private init; }
    public string Error { get; private init; } = "";

    public static AuthResult Ok() => new() { Success = true };
    public static AuthResult Fail(string error, int httpStatus = 0) => new() { Success = false, Error = TranslateAuthError(error, httpStatus) };
    public static AuthResult NetworkFail(Exception ex) => new()
    {
        Success = false,
        Error = ex is TaskCanceledException ? "连接服务器超时，请检查网络与地址。" : "无法连接服务器：" + Trim(ex.Message),
    };

    private static string Trim(string s)
    {
        var i = s.IndexOf('\n');
        return (i > 0 ? s[..i] : s).Trim();
    }

    private static string TranslateAuthError(string error, int httpStatus)
    {
        return error switch
        {
            "email_taken" => "该邮箱已注册。",
            "bad_email" => "邮箱格式不正确。",
            "bad_password" => "密码长度需为 8-256 位。",
            "invalid_invite" => "邀请码不正确。",
            "invalid_credentials" => "邮箱或密码错误。",
            "too_many_attempts" => "尝试次数过多，请 1 分钟后再试。",
            "unauthorized" => "登录已过期，请重新登录。",
            "bad_json" => "服务器响应不是有效 JSON。",
            _ => httpStatus > 0 ? $"请求失败（HTTP {httpStatus}）" : $"请求失败：{error}",
        };
    }
}
