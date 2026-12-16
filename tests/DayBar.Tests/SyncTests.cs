using System.Text.Json;
using DayBar.Models;
using DayBar.Services;
using Microsoft.Data.Sqlite;

namespace DayBar.Tests;

/// <summary>云同步端到端协议测试：用内存假服务器（FakeDayBarServer）跑真实的 HTTP 推拉流程，
/// 验证注册引导上传、双设备复制、冲突服务器胜出、远端删除墓碑与 outbox 折叠次序。</summary>
public class SyncTests
{
    /// <summary>一台「设备」：独立数据目录 + Store + SyncService。</summary>
    private sealed class Device : IDisposable
    {
        public TempDirectory Temp = null!;
        public Store Store = null!;
        public SyncService Sync = null!;

        public static Device Create()
        {
            var d = new Device
            {
                Temp = new TempDirectory(),
            };
            d.Store = new Store(d.Temp.DirectoryPath);
            d.Sync = new SyncService(new SyncStore(d.Store), d.Store);
            return d;
        }

        public void Dispose()
        {
            Sync.Dispose();
            Temp.Dispose();
        }
    }

    [Fact]
    public async Task FirstSync_UploadsPreAccountLocalData_AndReplicatesToSecondDevice()
    {
        using var server = new FakeDayBarServer();
        using var a = Device.Create();

        // 模拟 3.7→4.0 升级：这些数据在登录前就已存在（InsertTask 自带 outbox），
        // 或绕过 outbox 的存量数据（由引导登记补推）。
        var t1 = new TaskItem { Title = "存量任务一", Category = "工作" };
        a.Store.InsertTask(t1);
        var t2 = new TaskItem { Title = "存量任务二", DueAt = DateTime.Now.AddDays(1) };
        t2.Subtasks.Add(new Subtask { Title = "子任务甲" });
        a.Store.InsertTask(t2);
        a.Store.SaveSettings(new Dictionary<string, string> { ["fontScale"] = "1.3", ["remindEnabled"] = "0" });

        // 再补一条「从无 outbox」的实体（等价旧版本存量数据）——删掉 outbox 再验证引导。
        var legacy = new TaskItem { Title = "旧版升级数据" };
        a.Store.InsertTask(legacy);
        using (var conn = a.Temp.OpenConnection())
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM outbox WHERE entity='task' AND entity_id=$uid";
            cmd.Parameters.AddWithValue("$uid", legacy.Uid);
            cmd.ExecuteNonQuery();
        }

        var reg = await a.Sync.RegisterAsync(server.Url, "user@example.com", "password123", "甲", null);
        Assert.True(reg.Success, reg.Error);
        await a.Sync.SyncNowAsync();

        Assert.Equal(3, server.TaskCount);                     // 存量全部上云
        Assert.True(a.Store.GetEntityVersion("task", legacy.Uid) > 0);
        Assert.Equal(0, a.Sync.ConflictsCount());

        // 第二台设备：登录 → 首次拉取应有全部数据（含子任务与账号级设置）。
        using var b = Device.Create();
        var login = await b.Sync.LoginAsync(server.Url, "user@example.com", "password123");
        Assert.True(login.Success, login.Error);
        await b.Sync.SyncNowAsync();

        var bTasks = b.Store.LoadTasks();
        Assert.Equal(3, bTasks.Count);
        var b2 = bTasks.Single(t => t.Title == "存量任务二");
        Assert.Single(b2.Subtasks);
        Assert.Equal("子任务甲", b2.Subtasks[0].Title);
        // 账号级设置（提醒开关）复制到 B；外观类键是设备级的，不上传也不回灌。
        Assert.Equal("0", b.Store.LoadSettings()["remindEnabled"]);
        Assert.False(b.Store.LoadSettings().ContainsKey("fontScale"));

        // B 新增任务 → A 拉取后可见（完整往返）。
        b.Store.InsertTask(new TaskItem { Title = "B 的新任务" });
        await b.Sync.SyncNowAsync();
        await a.Sync.SyncNowAsync();
        Assert.Contains(a.Store.LoadTasks(), t => t.Title == "B 的新任务");
    }

    [Fact]
    public async Task ConcurrentEdit_ServerWins_LoserArchived()
    {
        using var server = new FakeDayBarServer();
        using var a = Device.Create();
        using var b = Device.Create();

        var task = new TaskItem { Title = "原文" };
        a.Store.InsertTask(task);
        Assert.True((await a.Sync.RegisterAsync(server.Url, "user@example.com", "password123", null, null)).Success);
        await a.Sync.SyncNowAsync();
        Assert.True((await b.Sync.LoginAsync(server.Url, "user@example.com", "password123")).Success);
        await b.Sync.SyncNowAsync();
        Assert.Single(b.Store.LoadTasks());

        // B 先推：base 相符 → 服务器版本前进。
        var bTask = b.Store.LoadTasks().Single();
        bTask.Title = "B改";
        b.Store.UpdateTask(bTask);
        await b.Sync.SyncNowAsync();

        // A 后推：base 落后 → 冲突。预期：A 落到服务器版本，A 的版本归档可查。
        var aTask = a.Store.LoadTasks().Single();
        aTask.Title = "A改";
        a.Store.UpdateTask(aTask);
        await a.Sync.SyncNowAsync();

        Assert.Equal("B改", a.Store.LoadTasks().Single().Title);
        Assert.Equal(1, a.Sync.ConflictsCount());
        var conflict = a.Sync.ListConflicts().Single();
        Assert.Equal("conflict", conflict.Reason);
        // payload/snapshot 是 JSON 文本（非 ASCII 默认转义为 \uXXXX），按字段解析后断言。
        Assert.Equal("A改", JsonTitle(conflict.LocalPayload!));
        Assert.Equal("B改", JsonTitle(JsonDocument.Parse(conflict.ServerSnapshot!).RootElement.GetProperty("data")));
        Assert.Equal(0, b.Sync.ConflictsCount());
    }

    [Fact]
    public async Task RemoteDelete_ConsumesLocalPendingEdit_AsServerDeleted()
    {
        using var server = new FakeDayBarServer();
        using var a = Device.Create();
        using var b = Device.Create();

        var task = new TaskItem { Title = "将被删除" };
        a.Store.InsertTask(task);
        Assert.True((await a.Sync.RegisterAsync(server.Url, "user@example.com", "password123", null, null)).Success);
        await a.Sync.SyncNowAsync();
        Assert.True((await b.Sync.LoginAsync(server.Url, "user@example.com", "password123")).Success);
        await b.Sync.SyncNowAsync();
        var uid = b.Store.LoadTasks().Single().Uid;

        // B 本地修改但暂不推送（离线编辑）。
        var bTask = b.Store.LoadTasks().Single();
        bTask.Title = "B 的未推修改";
        b.Store.UpdateTask(bTask);

        // A 删除并同步：服务器实体消失，留下 delete 墓碑。
        var aTask = a.Store.LoadTasks().Single();
        a.Store.DeleteTask(aTask.Id);
        await a.Sync.SyncNowAsync();
        Assert.Equal(0, server.TaskCount);

        // B 同步：待推 upsert 撞「服务器已删」（server=null）→ 接受删除并把本地修改归档。
        await b.Sync.SyncNowAsync();
        Assert.Empty(b.Store.LoadTasks());
        Assert.Equal(0, a.Store.GetEntityVersion("task", uid));
        var conflict = Assert.Single(b.Sync.ListConflicts());
        Assert.Equal("server-deleted", conflict.Reason);
        Assert.Equal("B 的未推修改", JsonTitle(conflict.LocalPayload!));
    }

    /// <summary>从任务 DTO JSON（或其根元素）里取 title 字段，规避非 ASCII 转义差异。</summary>
    private static string JsonTitle(string json) =>
        JsonDocument.Parse(json).RootElement.GetProperty("title").GetString()!;

    private static string JsonTitle(JsonElement element) => element.GetProperty("title").GetString()!;

    [Fact]
    public void OutboxCollapse_PrefersNewerTimestamp_OverNewerRowid()
    {
        // 引导快照入队更晚（rowid 更大）但时间戳是快照时刻（更早）；
        // 用户编辑入队更早（rowid 更小）但时间戳更晚。折叠必须选用户编辑，
        // 否则引导快照会覆盖快照之后发生的用户修改（丢编辑）。
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        var sync = new SyncStore(store);
        var t = new TaskItem { Title = "原始" };
        store.InsertTask(t);

        sync.Enqueue(new OutboxOp
        {
            OpId = "user-edit",
            Entity = "task",
            EntityId = t.Uid,
            Kind = "upsert",
            BaseVersion = 0,
            Payload = "user",
            CreatedAt = DateTime.Now,
        });
        sync.Enqueue(new OutboxOp
        {
            OpId = "bootstrap-snap",
            Entity = "task",
            EntityId = t.Uid,
            Kind = "upsert",
            BaseVersion = 0,
            Payload = "snap",
            CreatedAt = DateTime.Now.AddMinutes(-5),
        });

        var collapsed = sync.LoadOutboxCollapsed(10);
        var op = Assert.Single(collapsed);
        Assert.Equal("user-edit", op.OpId);
    }

    [Fact]
    public async Task AppearanceSettings_StayLocal_AndIgnoreServerValues()
    {
        using var server = new FakeDayBarServer();
        using var a = Device.Create();
        using var b = Device.Create();

        a.Store.SaveSettings(new Dictionary<string, string> { ["fontScale"] = "1.3", ["darkTheme"] = "1" });
        Assert.True((await a.Sync.RegisterAsync(server.Url, "user@example.com", "password123", null, null)).Success);
        await a.Sync.SyncNowAsync();
        // 外观键没有进同步层：既没有版本号，也没有待推操作。
        Assert.Equal(0, a.Store.GetEntityVersion("setting", "fontScale"));
        using (var conn = a.Temp.OpenConnection())
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM outbox WHERE entity='setting' AND entity_id='fontScale'";
            Assert.Equal(0L, (long)cmd.ExecuteScalar()!);
        }

        // B 登录拉取：A 的外观不应出现在 B 上。
        Assert.True((await b.Sync.LoginAsync(server.Url, "user@example.com", "password123")).Success);
        await b.Sync.SyncNowAsync();
        Assert.False(b.Store.LoadSettings().ContainsKey("fontScale"));
        Assert.False(b.Store.LoadSettings().ContainsKey("darkTheme"));

        // B 自己改外观 → 不同步；A 拉取后仍是自己原来的外观。
        b.Store.SaveSettings(new Dictionary<string, string> { ["fontScale"] = "0.9" });
        await b.Sync.SyncNowAsync();
        await a.Sync.SyncNowAsync();
        Assert.Equal("1.3", a.Store.LoadSettings()["fontScale"]);
        Assert.Equal("0.9", b.Store.LoadSettings()["fontScale"]);

        // 服务器上的旧外观值（其他设备在旧版本推上去的）不得回灌，也不得被远端删除抹掉。
        a.Store.ApplyServerSetting("fontScale", "1.5", 99);
        a.Store.ApplyServerDelete("setting", "darkTheme");
        var settings = a.Store.LoadSettings();
        Assert.Equal("1.3", settings["fontScale"]);
        Assert.Equal("1", settings["darkTheme"]);
    }

    [Fact]
    public void LocalOnlySettingOps_ArePurged_WhenSyncStoreIsCreated()
    {
        using var temp = new TempDirectory();
        var store = new Store(temp.DirectoryPath);
        var sync = new SyncStore(store);

        // 模拟旧版本残留：外观键曾被当账号级键入队并记过版本。
        sync.Enqueue(new OutboxOp
        {
            OpId = "legacy-appearance",
            Entity = "setting",
            EntityId = "fontScale",
            Kind = "upsert",
            BaseVersion = 0,
            Payload = "1.3",
            CreatedAt = DateTime.Now,
        });
        sync.Enqueue(new OutboxOp
        {
            OpId = "account-level",
            Entity = "setting",
            EntityId = "remindEnabled",
            Kind = "upsert",
            BaseVersion = 0,
            Payload = "0",
            CreatedAt = DateTime.Now,
        });
        store.SetEntityVersion("setting", "fontScale", 7);
        Assert.Equal(2, sync.OutboxCount());

        _ = new SyncStore(store);

        var op = Assert.Single(sync.LoadOutboxCollapsed(10));
        Assert.Equal("account-level", op.OpId);
        Assert.Equal(0, store.GetEntityVersion("setting", "fontScale"));
    }
}
