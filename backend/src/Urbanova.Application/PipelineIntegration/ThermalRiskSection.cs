using System.Text.Json;
using System.Text.Json.Serialization;

namespace Urbanova.Application.PipelineIntegration;

/// <summary>Contract Object 3 — <c>thermal_risk</c>.</summary>
public sealed class ThermalRiskSection
{
    [JsonPropertyName("formula")]
    public TriFormula? Formula { get; init; }

    [JsonPropertyName("site_statistics")]
    public TriStatistics? SiteStatistics { get; init; }

    [JsonPropertyName("classification")]
    public TriClassification? Classification { get; init; }

    [JsonPropertyName("distribution")]
    public List<TriDistributionBin>? Distribution { get; init; }

    /// <summary>
    /// All zones, sorted by <c>tri_score</c> DESC in the contract. Array order is an ordering
    /// guarantee only — it is NOT a geometry identity and is never used as one (see
    /// PipelineResponseValidator: identity is the zone_id only).
    /// </summary>
    [JsonPropertyName("zone_scores")]
    public List<ZoneScore>? ZoneScores { get; init; }

    /// <summary>Unknown additive members of this section.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalFields { get; init; }
}

public sealed class TriFormula
{
    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("weights")]
    public TriFactorWeights? Weights { get; init; }

    [JsonPropertyName("normalization")]
    public string? Normalization { get; init; }
}

public sealed class TriStatistics
{
    [JsonPropertyName("min")]
    public double? Min { get; init; }

    [JsonPropertyName("max")]
    public double? Max { get; init; }

    [JsonPropertyName("mean")]
    public double? Mean { get; init; }

    [JsonPropertyName("median")]
    public double? Median { get; init; }

    [JsonPropertyName("p75")]
    public double? P75 { get; init; }

    [JsonPropertyName("p90")]
    public double? P90 { get; init; }
}

public sealed class TriClassification
{
    [JsonPropertyName("thresholds")]
    public TriThresholds? Thresholds { get; init; }

    [JsonPropertyName("counts")]
    public TriClassCounts? Counts { get; init; }

    [JsonPropertyName("percentages")]
    public TriClassPercentages? Percentages { get; init; }
}

public sealed class TriThresholds
{
    [JsonPropertyName("acceptable")]
    public TriThresholdBand? Acceptable { get; init; }

    [JsonPropertyName("moderate")]
    public TriThresholdBand? Moderate { get; init; }

    [JsonPropertyName("problem")]
    public TriThresholdBand? Problem { get; init; }
}

/// <summary>
/// One documented TRI band. The contract's shared boundaries (0.35, 0.60) do not define
/// inclusive/exclusive semantics; this repository never encodes or interprets them.
/// </summary>
public sealed class TriThresholdBand
{
    [JsonPropertyName("min")]
    public double? Min { get; init; }

    [JsonPropertyName("max")]
    public double? Max { get; init; }

    [JsonPropertyName("label")]
    public string? Label { get; init; }
}

public sealed class TriClassCounts
{
    [JsonPropertyName("acceptable")]
    public int? Acceptable { get; init; }

    [JsonPropertyName("moderate")]
    public int? Moderate { get; init; }

    [JsonPropertyName("problem")]
    public int? Problem { get; init; }
}

public sealed class TriClassPercentages
{
    [JsonPropertyName("acceptable")]
    public double? Acceptable { get; init; }

    [JsonPropertyName("moderate")]
    public double? Moderate { get; init; }

    [JsonPropertyName("problem")]
    public double? Problem { get; init; }
}

public sealed class TriDistributionBin
{
    [JsonPropertyName("range")]
    public string? Range { get; init; }

    [JsonPropertyName("zone_count")]
    public int? ZoneCount { get; init; }

    [JsonPropertyName("pct")]
    public double? Pct { get; init; }
}

public sealed class ZoneScore
{
    [JsonPropertyName("zone_id")]
    public string? ZoneId { get; init; }

    [JsonPropertyName("tri_score")]
    public double? TriScore { get; init; }

    [JsonPropertyName("condition_class")]
    public ConditionClass? ConditionClass { get; init; }

    [JsonPropertyName("tri_percentile")]
    public double? TriPercentile { get; init; }

    [JsonPropertyName("dominant_cause")]
    public DominantCause? DominantCause { get; init; }

    /// <summary>Unknown additive members of this zone entry.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalFields { get; init; }
}
