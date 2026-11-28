using System.Text.Json.Serialization;

namespace Urbanova.Application.AiEngine;

/// <summary>
/// Parsed <c>/internal/health</c> response (upstream <c>HealthResponse</c>, contract 2.0). Wire
/// names are the upstream snake_case names. <c>Status</c> is required by the upstream contract;
/// the client rejects anything other than "ok".
/// </summary>
public sealed class AiEngineHealthResponse
{
    [JsonPropertyName("status")]
    public string? Status { get; set; }

    [JsonPropertyName("engine_version")]
    public string? EngineVersion { get; set; }

    [JsonPropertyName("contract_version")]
    public string? ContractVersion { get; set; }

    [JsonPropertyName("mode")]
    public string? Mode { get; set; }
}
