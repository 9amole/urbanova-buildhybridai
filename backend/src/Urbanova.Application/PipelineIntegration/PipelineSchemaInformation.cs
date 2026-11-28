using System.Text.Json;
using System.Text.Json.Serialization;

namespace Urbanova.Application.PipelineIntegration;

/// <summary>Contract <c>_schema</c> metadata block (schema version 2.0).</summary>
public sealed class PipelineSchemaInformation
{
    [JsonPropertyName("version")]
    public string? Version { get; init; }

    [JsonPropertyName("generator")]
    public string? Generator { get; init; }

    [JsonPropertyName("generated_at")]
    public DateTimeOffset? GeneratedAt { get; init; }

    [JsonPropertyName("data_confidence")]
    public DataConfidence? DataConfidence { get; init; }

    [JsonPropertyName("tri_active_weights")]
    public TriFactorWeights? TriActiveWeights { get; init; }

    /// <summary>Unknown additive members of the metadata block.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalFields { get; init; }
}

/// <summary>
/// The six documented TRI factor weights. Reused for both <c>_schema.tri_active_weights</c>
/// and <c>thermal_risk.formula.weights</c> (contract §_schema / Object 3).
/// </summary>
public sealed class TriFactorWeights
{
    [JsonPropertyName("LST")]
    public double? Lst { get; init; }

    [JsonPropertyName("NDVI")]
    public double? Ndvi { get; init; }

    [JsonPropertyName("ISF")]
    public double? Isf { get; init; }

    [JsonPropertyName("SVF")]
    public double? Svf { get; init; }

    [JsonPropertyName("Solar")]
    public double? Solar { get; init; }

    [JsonPropertyName("BCR")]
    public double? Bcr { get; init; }
}
