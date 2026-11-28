using System.Text.Json.Serialization;

namespace Urbanova.Application.AiEngine;

/// <summary>
/// Parsed <c>/internal/ready</c> response (upstream <c>ReadyResponse</c>, contract 2.0). Status is
/// one of the upstream literals: "ok", "degraded" or "fail" — these are a strict set because the
/// upstream model defines them. Check statuses use the same set; check names stay free-form
/// (the upstream allows arbitrary check ids).
/// </summary>
public sealed class AiEngineReadinessResponse
{
    /// <summary>Upstream readiness status; required, one of "ok", "degraded" or "fail".</summary>
    [JsonPropertyName("status")]
    public string? Status { get; set; }

    /// <summary>Upstream check map (name → check). Required.</summary>
    [JsonPropertyName("checks")]
    public Dictionary<string, AiEngineReadinessCheck>? Checks { get; set; }
}

/// <summary>
/// One readiness check entry (upstream <c>Check</c>): status is one of the upstream literals
/// "ok", "degraded" or "fail"; <c>Reason</c> is optional.
/// </summary>
public sealed class AiEngineReadinessCheck
{
    [JsonPropertyName("status")]
    public string? Status { get; set; }

    [JsonPropertyName("reason")]
    public string? Reason { get; set; }
}
