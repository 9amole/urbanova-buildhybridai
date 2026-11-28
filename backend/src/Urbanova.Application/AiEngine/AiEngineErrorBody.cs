using System.Text.Json.Serialization;

namespace Urbanova.Application.AiEngine;

/// <summary>
/// The one error shape of the private AI service contract (upstream <c>ErrorBody</c>, contract
/// 2.0, adopted byte-for-byte). The envelope wraps a single <see cref="Error"/>.
/// </summary>
public sealed class AiEngineErrorBody
{
    [JsonPropertyName("error")]
    public AiEngineErrorInfo? Error { get; set; }
}

/// <summary>
/// The inner error payload (upstream <c>ErrorInfo</c>). <c>Code</c>, <c>Message</c> and
/// <c>Retryable</c> are required by the upstream contract; <c>Details</c> and <c>RequestId</c> are
/// optional (upstream defaults them). The codes are the upstream literals.
/// </summary>
public sealed class AiEngineErrorInfo
{
    [JsonPropertyName("code")]
    public string? Code { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }

    [JsonPropertyName("details")]
    public List<AiEngineErrorDetail> Details { get; set; } = [];

    [JsonPropertyName("request_id")]
    public string? RequestId { get; set; }

    [JsonPropertyName("retryable")]
    public bool? Retryable { get; set; }
}

/// <summary>
/// One detail entry of an <see cref="AiEngineErrorInfo"/> (upstream <c>ErrorDetail</c>): a path
/// (<c>Loc</c>, strings and/or ints) plus the required text (<c>Msg</c>).
/// </summary>
public sealed class AiEngineErrorDetail
{
    [JsonPropertyName("loc")]
    public List<object>? Loc { get; set; }

    [JsonPropertyName("msg")]
    public string? Msg { get; set; }
}
