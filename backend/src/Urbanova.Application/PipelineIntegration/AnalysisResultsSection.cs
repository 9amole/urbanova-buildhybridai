using System.Text.Json;
using System.Text.Json.Serialization;

namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Contract Object 2 — <c>analysis_results</c>. The <c>variables</c> object is an extensible
/// dictionary keyed by variable name; the contract demonstrates concrete entries for LST_C
/// and NDVI and elides the rest, so only the structurally proven summary shape
/// (stats / availability / source / unit) is modeled here — no elided nested fields are invented.
/// </summary>
public sealed class AnalysisResultsSection
{
    [JsonPropertyName("variables")]
    public Dictionary<string, AnalysisVariableSummary>? Variables { get; init; }

    [JsonPropertyName("data_confidence")]
    public DataConfidence? DataConfidence { get; init; }

    [JsonPropertyName("note")]
    public string? Note { get; init; }

    /// <summary>Unknown additive members of this section.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalFields { get; init; }
}

/// <summary>One entry of <c>analysis_results.variables</c>.</summary>
public sealed class AnalysisVariableSummary
{
    [JsonPropertyName("stats")]
    public AnalysisVariableStats? Stats { get; init; }

    [JsonPropertyName("availability")]
    public AnalysisVariableAvailability? Availability { get; init; }

    [JsonPropertyName("source")]
    public string? Source { get; init; }

    [JsonPropertyName("unit")]
    public string? Unit { get; init; }

    /// <summary>Unknown additive members of this variable entry.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalFields { get; init; }
}

public sealed class AnalysisVariableStats
{
    [JsonPropertyName("count")]
    public int? Count { get; init; }

    [JsonPropertyName("min")]
    public double? Min { get; init; }

    [JsonPropertyName("max")]
    public double? Max { get; init; }

    [JsonPropertyName("mean")]
    public double? Mean { get; init; }

    [JsonPropertyName("median")]
    public double? Median { get; init; }
}

public sealed class AnalysisVariableAvailability
{
    [JsonPropertyName("available")]
    public int? Available { get; init; }

    [JsonPropertyName("total")]
    public int? Total { get; init; }

    [JsonPropertyName("coverage_pct")]
    public double? CoveragePct { get; init; }
}
