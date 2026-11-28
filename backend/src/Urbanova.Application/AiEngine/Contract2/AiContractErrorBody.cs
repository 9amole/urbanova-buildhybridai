using System.Text.Json;
using System.Text.Json.Serialization;

namespace Urbanova.Application.AiEngine.Contract2;

/// <summary>
/// Upstream <c>ErrorBody</c> (contract 2.0; adopted, parsed strictly by E3). One <c>error</c> member. E3 preserves
/// HTTP status, upstream code, message, details, request_id (when present) and retryable; Retry-After is preserved
/// by the client. No raw body is retained. Integer enum values are rejected; unknown codes are rejected.
/// </summary>
internal sealed class AiContractErrorBody
{
    [JsonRequired]
    [JsonPropertyName("error")]
    public AiContractErrorInfo Error { get; set; } = new();
}

/// <summary>Upstream <c>ErrorInfo</c>; <c>code</c>, <c>message</c>, <c>retryable</c> required; <c>details</c>/<c>request_id</c> optional.</summary>
internal sealed class AiContractErrorInfo
{
    [JsonRequired]
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty; // upstream literal; validated against the known set

    [JsonRequired]
    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;

    [JsonPropertyName("details")]
    public List<AiContractErrorDetail> Details { get; set; } = [];

    [JsonPropertyName("request_id")]
    public string? RequestId { get; set; } // preserved when present; never replaces .NET correlation

    [JsonRequired]
    [JsonPropertyName("retryable")]
    public bool Retryable { get; set; }
}

/// <summary>
/// Upstream <c>ErrorDetail</c>: <c>loc</c> (strings and/or integers; strict scalars) + required <c>msg</c>.
/// <c>loc</c> segments are kept as raw scalar <see cref="JsonElement"/>s; anything else is rejected by the strict parser.
/// </summary>
internal sealed class AiContractErrorDetail
{
    [JsonPropertyName("loc")]
    public List<JsonElement> Loc { get; set; } = [];

    [JsonRequired]
    [JsonPropertyName("msg")]
    public string Msg { get; set; } = string.Empty;
}
