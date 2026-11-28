using System.Text.Json;
using System.Text.Json.Serialization;

namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Contract Object 8 — <c>cost_estimate</c>: pipeline-estimated capital costs, fixed to EGP
/// and price year 2026 in schema version 2.0. These values are estimates, never validated
/// market quotes, and must remain separate from user/catalog CostEstimate records.
/// </summary>
public sealed class CostEstimateSection
{
    [JsonPropertyName("currency")]
    public string? Currency { get; init; }

    [JsonPropertyName("price_year")]
    public int? PriceYear { get; init; }

    [JsonPropertyName("total_cost_egp")]
    public decimal? TotalCostEgp { get; init; }

    [JsonPropertyName("by_priority")]
    public CostByPriority? ByPriority { get; init; }

    [JsonPropertyName("by_intervention")]
    public List<InterventionCostRow>? ByIntervention { get; init; }

    [JsonPropertyName("roi_metrics")]
    public CostRoiMetrics? RoiMetrics { get; init; }

    [JsonPropertyName("disclaimer")]
    public string? Disclaimer { get; init; }

    /// <summary>Unknown additive members of this section.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalFields { get; init; }
}

public sealed class CostByPriority
{
    [JsonPropertyName("immediate_egp")]
    public decimal? ImmediateEgp { get; init; }

    [JsonPropertyName("planned_egp")]
    public decimal? PlannedEgp { get; init; }

    [JsonPropertyName("preventive_egp")]
    public decimal? PreventiveEgp { get; init; }
}

public sealed class InterventionCostRow
{
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    [JsonPropertyName("name_en")]
    public string? NameEn { get; init; }

    [JsonPropertyName("name_ar")]
    public string? NameAr { get; init; }

    [JsonPropertyName("zones")]
    public int? Zones { get; init; }

    [JsonPropertyName("total_egp")]
    public decimal? TotalEgp { get; init; }

    [JsonPropertyName("cost_egp_m2")]
    public decimal? CostEgpM2 { get; init; }

    [JsonPropertyName("total_area_m2")]
    public double? TotalAreaM2 { get; init; }

    [JsonPropertyName("pct_of_budget")]
    public double? PctOfBudget { get; init; }
}

public sealed class CostRoiMetrics
{
    [JsonPropertyName("tri_points_reduced")]
    public double? TriPointsReduced { get; init; }

    [JsonPropertyName("cost_per_tri_point_egp")]
    public decimal? CostPerTriPointEgp { get; init; }

    [JsonPropertyName("cost_per_zone_treated_egp")]
    public decimal? CostPerZoneTreatedEgp { get; init; }
}
