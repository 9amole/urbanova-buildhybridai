using System.Text.Json;
using System.Text.Json.Serialization;

namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Contract Object 7 — <c>expected_impact</c>. Sign convention (contract §4): negative
/// delta_lst / delta_utci means cooling, negative delta_tri means risk reduction. The
/// disclaimer text in the contract sample is truncated; the full text is pending AI/Data.
/// </summary>
public sealed class ExpectedImpactSection
{
    [JsonPropertyName("scope")]
    public string? Scope { get; init; }

    [JsonPropertyName("zones_assessed")]
    public int? ZonesAssessed { get; init; }

    [JsonPropertyName("aggregate")]
    public ExpectedImpactAggregate? Aggregate { get; init; }

    [JsonPropertyName("pre_intervention")]
    public ExpectedImpactStats? PreIntervention { get; init; }

    [JsonPropertyName("post_intervention_estimate")]
    public ExpectedImpactStats? PostInterventionEstimate { get; init; }

    [JsonPropertyName("per_zone")]
    public List<ExpectedImpactPerZone>? PerZone { get; init; }

    [JsonPropertyName("disclaimer")]
    public string? Disclaimer { get; init; }

    /// <summary>Unknown additive members of this section.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalFields { get; init; }
}

public sealed class ExpectedImpactAggregate
{
    [JsonPropertyName("mean_delta_lst_c")]
    public double? MeanDeltaLstC { get; init; }

    [JsonPropertyName("mean_delta_tri_abs")]
    public double? MeanDeltaTriAbs { get; init; }

    [JsonPropertyName("mean_delta_utci_c")]
    public double? MeanDeltaUtciC { get; init; }

    [JsonPropertyName("total_delta_tri_all_priority_zones")]
    public double? TotalDeltaTriAllPriorityZones { get; init; }
}

public sealed class ExpectedImpactStats
{
    [JsonPropertyName("mean_tri")]
    public double? MeanTri { get; init; }

    [JsonPropertyName("max_tri")]
    public double? MaxTri { get; init; }

    [JsonPropertyName("median_tri")]
    public double? MedianTri { get; init; }
}

public sealed class ExpectedImpactPerZone
{
    [JsonPropertyName("zone_id")]
    public string? ZoneId { get; init; }

    [JsonPropertyName("tri_before")]
    public double? TriBefore { get; init; }

    [JsonPropertyName("tri_after")]
    public double? TriAfter { get; init; }

    [JsonPropertyName("delta_lst_c")]
    public double? DeltaLstC { get; init; }

    [JsonPropertyName("delta_utci_c")]
    public double? DeltaUtciC { get; init; }
}
