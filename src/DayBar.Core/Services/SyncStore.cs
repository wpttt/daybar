using System;
using System.Collections.Generic;
using System.IO;
using DayBar.Models;
using Microsoft.Data.Sqlite;

namespace DayBar.Services;

/// <summary>4.0 云同步：账号信息（单账号，存本地 settings 表外的独立表以便扩展）。</summary>
public class SyncAccount
{
    public string UserId { get; set; } = "";
    public string Email { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Token { get; set; } = "";
    public long ExpiresAt { get; set; } // Unix 秒
}

/// <summary>同步元数据：游标与各实体已知的服务端版本。</summary>
public class SyncMeta
{
    public long Cursor { get; set; }
    public string? ServerUrl { get; set; }
}

public class OutboxOp
{
    public long RowId { get; set; }
    public string OpId { get; set; } = "";      // 幂等键：Guid N hex
    public string Entity { get; set; } = "";    // task | setting
    public string EntityId { get; set; } = "";  // tasks.uuid / settings 键名
    public string Kind { get; set; } = "";      // upsert | delete
    public long BaseVersion { get; set; }
    public string? Payload { get; set; }        // JSON 快照（delete 为 null）
    public DateTime CreatedAt { get; set; }
}

public enum SyncStatus
{
    Disabled,   // 未登录
    Idle,       // 空闲
    Syncing,    // 推/拉进行中
    Offline,    // 网络/服务不可达
    Error,      // 协议/数据错误（需人工介入）
}

/// <summary>冲突归档行（设置页查看/导出用；完整本地与服务器快照都在库里）。</summary>
public class SyncConflictRow
{
    public DateTime CreatedAt { get; set; }
    public string Entity { get; set; } = "";
    public string EntityId { get; set; } = "";
    public string Reason { get; set; } = "";
    public string? LocalPayload { get; set; }
    public string? ServerSnapshot { get; set; }
}

/// <summary>
/// 4.0 同步会话，与 <see cref="Store"/> 共用同一个本地 SQLite 库：
/// 所有业务写入（任务/设置）在业务事务内同步登记 outbox，保证「落库即登记、登记即落库」。
/// 本类只负责把 outbox 推上服务端、把服务端变更应用到本地并把本地行推到最新版本。
/// </summary>
public class SyncStore
{
    private readonly Store _store;

    public SyncStore(Store store)
    {
        _store = store;
        // 外观类设置已改为设备级（不同步）：清掉旧版本残留的 outbox / sync_state，
        // 避免升级后这些键还被最后一次推上服务器或被误判为已同步。
        _store.PurgeLocalOnlySettingOps();
    }

    public SyncAccount? LoadAccount()
    {
        var d = _store.LoadSettings();
        if (!d.TryGetValue("sync.userId", out var userId) || string.IsNullOrEmpty(userId))
            return null;
        return new SyncAccount
        {
            UserId = userId,
            Email = d.TryGetValue("sync.email", out var e) ? e : "",
            DisplayName = d.TryGetValue("sync.displayName", out var n) ? n : "",
            Token = d.TryGetValue("sync.token", out var t) ? t : "",
            ExpiresAt = long.TryParse(d.TryGetValue("sync.expiresAt", out var x) ? x : "", out var exp) ? exp : 0,
        };
    }

    public void SaveAccount(SyncAccount account)
    {
        _store.SaveSettings(new Dictionary<string, string>
        {
            ["sync.userId"] = account.UserId,
            ["sync.email"] = account.Email,
            ["sync.displayName"] = account.DisplayName ?? "",
            ["sync.token"] = account.Token,
            ["sync.expiresAt"] = account.ExpiresAt.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
    }

    public void ClearAccount()
    {
        _store.SaveSettings(new Dictionary<string, string>
        {
            ["sync.userId"] = "",
            ["sync.email"] = "",
            ["sync.displayName"] = "",
            ["sync.token"] = "",
            ["sync.expiresAt"] = "0",
            ["sync.serverUrl"] = "",
        });
        _store.SaveSettings(new Dictionary<string, string> { ["sync.cursor"] = "0" });
    }

    public SyncMeta LoadMeta()
    {
        var d = _store.LoadSettings();
        return new SyncMeta
        {
            Cursor = long.TryParse(d.TryGetValue("sync.cursor", out var c) ? c : "0", out var v) ? v : 0,
            ServerUrl = d.TryGetValue("sync.serverUrl", out var u) ? (string.IsNullOrEmpty(u) ? null : u) : null,
        };
    }

    public void SaveCursor(long cursor)
        => _store.SaveSettings(new Dictionary<string, string>
        {
            ["sync.cursor"] = cursor.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });

    public void SaveServerUrl(string url)
        => _store.SaveSettings(new Dictionary<string, string> { ["sync.serverUrl"] = url });

    /// <summary>入队一条待推操作（业务事务内由 Store 调用）。</summary>
    public void Enqueue(OutboxOp op)
    {
        using var c = _store.OpenShared();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO outbox(op_id,entity,entity_id,kind,base_version,payload,created_at)
            VALUES($op,$e,$ei,$k,$bv,$p,$ca)
            """;
        cmd.Parameters.AddWithValue("$op", op.OpId);
        cmd.Parameters.AddWithValue("$e", op.Entity);
        cmd.Parameters.AddWithValue("$ei", op.EntityId);
        cmd.Parameters.AddWithValue("$k", op.Kind);
        cmd.Parameters.AddWithValue("$bv", op.BaseVersion);
        cmd.Parameters.AddWithValue("$p", (object?)op.Payload ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ca", op.CreatedAt.ToString("o"));
        cmd.ExecuteNonQuery();
    }

    public List<OutboxOp> LoadOutbox(int limit = 100)
    {
        var list = new List<OutboxOp>();
        using var c = _store.OpenShared();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT rowid,op_id,entity,entity_id,kind,base_version,payload,created_at FROM outbox ORDER BY rowid LIMIT $n";
        cmd.Parameters.AddWithValue("$n", limit);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new OutboxOp
            {
                RowId = r.GetInt64(0),
                OpId = r.GetString(1),
                Entity = r.GetString(2),
                EntityId = r.GetString(3),
                Kind = r.GetString(4),
                BaseVersion = r.GetInt64(5),
                Payload = r.IsDBNull(6) ? null : r.GetString(6),
                CreatedAt = DateTime.Parse(r.GetString(7), null, System.Globalization.DateTimeStyles.RoundtripKind),
            });
        }
        return list;
    }

    /// <summary>按幂等 op_id 删除已确认的 outbox 行。</summary>
    public void RemoveOutbox(string opId)
    {
        using var c = _store.OpenShared();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM outbox WHERE op_id=$op";
        cmd.Parameters.AddWithValue("$op", opId);
        cmd.ExecuteNonQuery();
    }

    public int OutboxCount()
    {
        using var c = _store.OpenShared();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM outbox";
        return (int)(long)cmd.ExecuteScalar()!;
    }

    /// <summary>实体是否有未推送的本地操作（pull 跳过回声/待决编辑的依据）。</summary>
    public bool HasPendingOutbox(string entity, string entityId)
    {
        using var c = _store.OpenShared();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM outbox WHERE entity=$e AND entity_id=$ei LIMIT 1";
        cmd.Parameters.AddWithValue("$e", entity);
        cmd.Parameters.AddWithValue("$ei", entityId);
        return cmd.ExecuteScalar() is not null;
    }

    /// <summary>按实体折叠后的待推列表：每实体取最新一条（早前操作已被最新快照取代）。
    /// 「最新」按 created_at 后 rowid 排序：created_at 在入队时取自写入时刻，早于引导
    /// 快照入队时间的用户编辑不会因 rowid 更小而被快照覆盖（防丢编辑）。</summary>
    public List<OutboxOp> LoadOutboxCollapsed(int maxEntities)
    {
        var list = new List<OutboxOp>();
        using var c = _store.OpenShared();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT o.rowid,o.op_id,o.entity,o.entity_id,o.kind,o.base_version,o.payload,o.created_at
            FROM outbox o
            WHERE o.rowid = (
                SELECT m.rowid FROM outbox m
                WHERE m.entity=o.entity AND m.entity_id=o.entity_id
                ORDER BY m.created_at DESC, m.rowid DESC LIMIT 1
            )
            ORDER BY o.rowid LIMIT $n
            """;
        cmd.Parameters.AddWithValue("$n", maxEntities);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new OutboxOp
            {
                RowId = r.GetInt64(0),
                OpId = r.GetString(1),
                Entity = r.GetString(2),
                EntityId = r.GetString(3),
                Kind = r.GetString(4),
                BaseVersion = r.GetInt64(5),
                Payload = r.IsDBNull(6) ? null : r.GetString(6),
                CreatedAt = DateTime.Parse(r.GetString(7), null, System.Globalization.DateTimeStyles.RoundtripKind),
            });
        }
        return list;
    }

    /// <summary>实体确认（ok/invalid/conflict 终态）后清掉它全部 outbox 行（含被折叠的旧操作）。</summary>
    public void RemoveOutboxForEntity(string entity, string entityId)
    {
        using var c = _store.OpenShared();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM outbox WHERE entity=$e AND entity_id=$ei";
        cmd.Parameters.AddWithValue("$e", entity);
        cmd.Parameters.AddWithValue("$ei", entityId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>冲突/非法操作归档：本地版本内容 + 服务器快照，供用户事后找回。</summary>
    public void ArchiveConflict(string entity, string entityId, string? localPayload, string? serverSnapshot, string reason)
    {
        using var c = _store.OpenShared();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO sync_conflicts(created_at,entity,entity_id,local_payload,server_snapshot,reason)
            VALUES($ca,$e,$ei,$lp,$ss,$r)
            """;
        cmd.Parameters.AddWithValue("$ca", DateTime.Now.ToString("o"));
        cmd.Parameters.AddWithValue("$e", entity);
        cmd.Parameters.AddWithValue("$ei", entityId);
        cmd.Parameters.AddWithValue("$lp", (object?)localPayload ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ss", (object?)serverSnapshot ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$r", reason ?? "");
        cmd.ExecuteNonQuery();
    }

    public int ConflictsCount()
    {
        using var c = _store.OpenShared();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sync_conflicts";
        return (int)(long)cmd.ExecuteScalar()!;
    }

    /// <summary>冲突归档列表（最新在前，默认 200 条）。</summary>
    public List<SyncConflictRow> ListConflicts(int limit = 200)
    {
        var list = new List<SyncConflictRow>();
        using var c = _store.OpenShared();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT created_at,entity,entity_id,local_payload,server_snapshot,reason
            FROM sync_conflicts ORDER BY rowid DESC LIMIT $n
            """;
        cmd.Parameters.AddWithValue("$n", limit);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new SyncConflictRow
            {
                CreatedAt = DateTime.Parse(r.GetString(0), null, System.Globalization.DateTimeStyles.RoundtripKind),
                Entity = r.GetString(1),
                EntityId = r.GetString(2),
                LocalPayload = r.IsDBNull(3) ? null : r.GetString(3),
                ServerSnapshot = r.IsDBNull(4) ? null : r.GetString(4),
                Reason = r.GetString(5),
            });
        }
        return list;
    }

    public void ClearConflicts()
    {
        using var c = _store.OpenShared();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM sync_conflicts";
        cmd.ExecuteNonQuery();
    }

    /// <summary>记录最近登录的账号（跨登出保存），登录时据此判断是否换了账号。</summary>
    public void SaveLastUserId(string userId)
        => _store.SaveSettings(new Dictionary<string, string> { ["sync.lastUserId"] = userId });

    public string? LoadLastUserId()
    {
        var d = _store.LoadSettings();
        return d.TryGetValue("sync.lastUserId", out var v) && !string.IsNullOrEmpty(v) ? v : null;
    }
}
