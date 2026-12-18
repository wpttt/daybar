using System.Text.Json.Nodes;

namespace DayBar.Tests;

/// <summary>内存版同步服务器：按 server/daybar-api.js 的协议语义实现 pull/push，
/// 供端到端协议测试使用（不依赖 Cloudflare 部署）。
/// 语义要点：全局递增 seq 兼实体版本；op_id 幂等重放；upsert 的 base 必须等于当前版本
/// （不存在时必须为 0）；delete base=0 视为已删；conflict 返回 {version,data} 快照，
/// 服务器无该实体时 server=null（客户端判为 server-deleted）。</summary>
internal sealed class FakeDayBarServer : IDisposable
{
    private readonly MiniHttpServer _http;
    private readonly object _gate = new();
    private long _seq;
    private readonly List<LogRow> _log = new();
    private readonly Dictionary<string, string> _replay = new(); // op_id → 首次结果 JSON
    private readonly Dictionary<string, string> _taskPayloads = new(); // uuid → DTO JSON
    private readonly Dictionary<string, long> _taskVersions = new();
    private readonly Dictionary<string, string> _settingValues = new();
    private readonly Dictionary<string, long> _settingVersions = new();

    private sealed record LogRow(long Seq, string Entity, string EntityId, string Op, string? PayloadJson, string Origin);

    public FakeDayBarServer() => _http = new MiniHttpServer(Handle);

    public string Url => _http.Url;

    /// <summary>服务器上现存的 task 实体数（不含墓碑）。</summary>
    public int TaskCount { get { lock (_gate) return _taskPayloads.Count; } }

    /// <summary>指定 uuid 的 task 当前在服务器上的 DTO JSON（不存在返回 null）。</summary>
    public string? TaskPayload(string uid) { lock (_gate) return _taskPayloads.TryGetValue(uid, out var p) ? p : null; }

    public void Dispose() => _http.Dispose();

    private (int, string) Handle(string method, string target, string? body)
    {
        try
        {
            var path = target;
            var query = "";
            var q = target.IndexOf('?');
            if (q >= 0)
            { path = target[..q]; query = target[(q + 1)..]; }
            if (method == "POST" && path == "/auth/register")
                return (200, AuthJson(body));
            if (method == "POST" && path == "/auth/login")
                return (200, AuthJson(body));
            if (method == "GET" && path == "/sync/pull")
                return Pull(query);
            if (method == "POST" && path == "/sync/push")
                return Push(body!);
            return (404, "{\"error\":\"not_found\"}");
        }
        catch (Exception ex)
        {
            return (500, new JsonObject { ["error"] = "internal", ["detail"] = ex.Message }.ToJsonString());
        }
    }

    private static string AuthJson(string? body)
    {
        // 不同邮箱视为不同账号：客户端「换账号」的清理逻辑靠 user_id 变化触发。
        // （push/pull 仍是全局的，不做用户隔离——这里只需要 user_id 能区分。）
        var email = "user@example.com";
        if (!string.IsNullOrEmpty(body))
        {
            try
            {
                var parsed = JsonNode.Parse(body) as JsonObject;
                var fromBody = parsed?["email"]?.GetValue<string>();
                if (!string.IsNullOrEmpty(fromBody))
                    email = fromBody;
            }
            catch
            {
                // 请求体不是预期 JSON：退回默认账号。
            }
        }
        var node = new JsonObject
        {
            ["user_id"] = "u:" + email,
            ["email"] = email,
            ["display_name"] = "测试用户",
            ["token"] = "tok:" + email,
            ["expires_at"] = DateTimeOffset.UtcNow.AddDays(90).ToUnixTimeSeconds(),
        };
        return node.ToJsonString();
    }

    private (int, string) Pull(string query)
    {
        lock (_gate)
        {
            long cursor = 0;
            foreach (var kv in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = kv.IndexOf('=');
                if (eq > 0 && kv[..eq] == "cursor")
                    long.TryParse(kv[(eq + 1)..], out cursor);
            }
            var changes = new JsonArray();
            var last = cursor;
            foreach (var row in _log.Where(r => r.Seq > cursor))
            {
                var change = new JsonObject
                {
                    ["seq"] = row.Seq,
                    ["entity"] = row.Entity,
                    ["entity_id"] = row.EntityId,
                    ["op"] = row.Op,
                    ["origin"] = row.Origin,
                };
                if (row.PayloadJson is not null)
                    change["payload"] = JsonNode.Parse(row.PayloadJson);
                changes.Add(change);
                last = row.Seq;
            }
            var response = new JsonObject { ["cursor"] = last, ["final"] = true, ["changes"] = changes };
            return (200, response.ToJsonString());
        }
    }

    private (int, string) Push(string body)
    {
        lock (_gate)
        {
            var root = JsonNode.Parse(body)!.AsObject();
            var ops = root["ops"]!.AsArray();
            if (ops.Count > 100)
                return (400, "{\"error\":\"too_many_ops\"}");
            var results = new JsonArray();
            foreach (var opNode in ops)
            {
                var op = opNode!.AsObject();
                var opId = op["op_id"]?.GetValue<string>() ?? "";
                if (opId.Length > 0 && _replay.TryGetValue(opId, out var replayed))
                {
                    results.Add(JsonNode.Parse(replayed));
                    continue;
                }
                var result = ApplyOp(op, opId);
                var resultJson = result.ToJsonString();
                if (opId.Length > 0)
                    _replay[opId] = resultJson;
                results.Add(result);
            }
            return (200, new JsonObject { ["results"] = results }.ToJsonString());
        }
    }

    private JsonNode ApplyOp(JsonObject op, string opId)
    {
        var entity = op["entity"]?.GetValue<string>() ?? "";
        var entityId = op["entity_id"]?.GetValue<string>() ?? "";
        var kind = op["kind"]?.GetValue<string>() ?? "";
        var baseVersion = op["base_version"]?.GetValue<long>() ?? 0;
        var payload = op["payload"];

        if (entity != "task" && entity != "setting")
            return Invalid(opId, "entity");
        if (entityId.Length == 0 || entityId.Length > 128)
            return Invalid(opId, "entity_id");
        if (kind != "upsert" && kind != "delete")
            return Invalid(opId, "kind");

        if (kind == "delete")
            return ApplyDelete(opId, entity, entityId, baseVersion);
        if (entity == "task")
        {
            var title = payload?["title"]?.GetValue<string>();
            if (string.IsNullOrEmpty(title))
                return Invalid(opId, "title");
            return ApplyUpsert(opId, entity, entityId, baseVersion, payload?.ToJsonString()!);
        }
        else
        {
            return ApplyUpsert(opId, entity, entityId, baseVersion, payload?.GetValue<string>() ?? "");
        }
    }

    private JsonNode ApplyUpsert(string opId, string entity, string entityId, long baseVersion, string dataJson)
    {
        var versions = entity == "task" ? _taskVersions : _settingVersions;
        var exists = versions.TryGetValue(entityId, out var current);
        if ((exists && baseVersion != current) || (!exists && baseVersion != 0))
            return Conflict(opId, entity, entityId);

        var next = ++_seq;
        if (entity == "task")
        {
            _taskPayloads[entityId] = dataJson;
            _taskVersions[entityId] = next;
        }
        else
        {
            _settingValues[entityId] = dataJson;
            _settingVersions[entityId] = next;
            dataJson = JsonValue.Create(dataJson)!.ToJsonString();
        }
        var changePayload = new JsonObject { ["version"] = next, ["data"] = JsonNode.Parse(dataJson) };
        _log.Add(new LogRow(next, entity, entityId, "upsert", changePayload.ToJsonString(), opId));
        return new JsonObject { ["op_id"] = opId, ["status"] = "ok", ["version"] = next };
    }

    private JsonNode ApplyDelete(string opId, string entity, string entityId, long baseVersion)
    {
        if (baseVersion == 0)
            return new JsonObject { ["op_id"] = opId, ["status"] = "ok", ["deleted"] = true, ["already"] = true };

        var versions = entity == "task" ? _taskVersions : _settingVersions;
        if (!versions.TryGetValue(entityId, out var current))
            return new JsonObject { ["op_id"] = opId, ["status"] = "ok", ["deleted"] = true, ["already"] = true };
        if (baseVersion != current)
            return Conflict(opId, entity, entityId);

        var next = ++_seq;
        versions.Remove(entityId);
        if (entity == "task")
            _taskPayloads.Remove(entityId);
        else
            _settingValues.Remove(entityId);
        _log.Add(new LogRow(next, entity, entityId, "delete", null, opId));
        return new JsonObject { ["op_id"] = opId, ["status"] = "ok", ["deleted"] = true, ["version"] = next };
    }

    private JsonNode Conflict(string opId, string entity, string entityId)
    {
        JsonNode? server = null;
        if (entity == "task" && _taskPayloads.TryGetValue(entityId, out var taskJson))
            server = new JsonObject { ["version"] = _taskVersions[entityId], ["data"] = JsonNode.Parse(taskJson) };
        else if (entity == "setting" && _settingValues.TryGetValue(entityId, out var value))
            server = new JsonObject { ["version"] = _settingVersions[entityId], ["data"] = value };
        return new JsonObject { ["op_id"] = opId, ["status"] = "conflict", ["server"] = server };
    }

    private static JsonNode Invalid(string opId, string field) =>
        new JsonObject { ["op_id"] = opId, ["status"] = "invalid", ["detail"] = field };
}
