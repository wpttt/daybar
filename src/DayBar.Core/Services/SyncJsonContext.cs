using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DayBar.Services;

/// <summary>登录/注册请求体（null 字段不写出，与旧版按需填字典的行为一致）。</summary>
internal sealed class AuthRequest
{
    [JsonPropertyName("email")] public string Email { get; set; } = "";
    [JsonPropertyName("password")] public string Password { get; set; } = "";
    [JsonPropertyName("display_name")] public string? DisplayName { get; set; }
    [JsonPropertyName("invite_code")] public string? InviteCode { get; set; }
}

/// <summary>推送批次请求体（server/daybar-api.js: POST /sync/push）。</summary>
internal sealed class PushRequest
{
    [JsonPropertyName("ops")] public List<PushOp> Ops { get; set; } = new();
}

internal sealed class PushOp
{
    [JsonPropertyName("op_id")] public string OpId { get; set; } = "";
    [JsonPropertyName("entity")] public string Entity { get; set; } = "";
    [JsonPropertyName("entity_id")] public string EntityId { get; set; } = "";
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("base_version")] public long BaseVersion { get; set; }
    // 旧版用字典构造，delete 的 payload 为 null 也会写出这个字段；这里保持同样的线上格式。
    [JsonPropertyName("payload")]
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public JsonElement? Payload { get; set; }
}

/// <summary>
/// 同步协议 JSON 源生成上下文（NativeAOT 下不依赖反射解析器）。
/// 新增需要通过 <see cref="SyncJson"/> 序列化/反序列化的类型时必须在这里登记。
/// </summary>
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ServerTaskDto))]
[JsonSerializable(typeof(AuthRequest))]
[JsonSerializable(typeof(PushRequest))]
[JsonSerializable(typeof(string))]
internal sealed partial class SyncJsonContext : JsonSerializerContext
{
}
