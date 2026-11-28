using System.Text.Json;
using System.Text.Json.Serialization;

namespace Urbanova.Application.PipelineIntegration;

/// <summary>Contract Object 5 — <c>cause_attribution</c>.</summary>
public sealed class CauseAttributionSection
{
    [JsonPropertyName("site_dominant_cause")]
    public DominantCause? SiteDominantCause { get; init; }

    [JsonPropertyName("cause_distribution")]
    public List<CauseDistributionRow>? CauseDistribution { get; init; }

    [JsonPropertyName("site_mean_attribution_pct")]
    public CauseMeanAttribution? SiteMeanAttributionPct { get; init; }

    [JsonPropertyName("factor_details")]
    public List<FactorDetail>? FactorDetails { get; init; }

    /// <summary>Unknown additive members of this section.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalFields { get; init; }
}

public sealed class CauseDistributionRow
{
    [JsonPropertyName("factor")]
    public DominantCause? Factor { get; init; }

    [JsonPropertyName("label")]
    public string? Label { get; init; }

    [JsonPropertyName("zones")]
    public int? Zones { get; init; }

    [JsonPropertyName("pct")]
    public double? Pct { get; init; }
}

/// <summary>
/// The six documented mean attribution percentages. Typed with the contract's exact factor
/// keys so missing documented factors surface as validation errors instead of silent gaps.
/// </summary>
public sealed class CauseMeanAttribution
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

public sealed class FactorDetail
{
    [JsonPropertyName("factor")]
    public DominantCause? Factor { get; init; }

    [JsonPropertyName("label")]
    public string? Label { get; init; }

    [JsonPropertyName("zones_count")]
    public int? ZonesCount { get; init; }

    [JsonPropertyName("zones_pct")]
    public double? ZonesPct { get; init; }

    [JsonPropertyName("mean_attribution_pct")]
    public double? MeanAttributionPct { get; init; }

    [JsonPropertyName("top_zones")]
    public List<FactorTopZone>? TopZones { get; init; }
}

public sealed class FactorTopZone
{
    [JsonPropertyName("zone_id")]
    public string? ZoneId { get; init; }

    [JsonPropertyName("tri_score")]
    public double? TriScore { get; init; }

    [JsonPropertyName("attribution_pct")]
    public double? AttributionPct { get; init; }

    [JsonPropertyName("cause_explanation")]
    public string? CauseExplanation { get; init; }
}
