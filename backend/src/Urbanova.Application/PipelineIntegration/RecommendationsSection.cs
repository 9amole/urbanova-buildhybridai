using System.Text.Json;
using System.Text.Json.Serialization;

namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Contract Object 6 — <c>recommendations</c>. For pipeline runs the pipeline is the
/// authoritative source of these candidate interventions; this section is never merged with
/// the legacy .NET rule engine output (which remains legacy-run-only). The full intervention
/// catalog is not yet defined in the contract, so only non-emptiness of ids/names is checked.
/// </summary>
public sealed class RecommendationsSection
{
    [JsonPropertyName("priority_breakdown")]
    public PriorityBreakdown? PriorityBreakdown { get; init; }

    [JsonPropertyName("intervention_tally")]
    public Dictionary<string, int>? InterventionTally { get; init; }

    [JsonPropertyName("zones_with_interventions")]
    public int? ZonesWithInterventions { get; init; }

    /// <summary>Sorted immediate-first, then by TRI descending (documented ordering only).</summary>
    [JsonPropertyName("zone_recommendations")]
    public List<ZoneRecommendation>? ZoneRecommendations { get; init; }

    /// <summary>Unknown additive members of this section.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalFields { get; init; }
}

public sealed class PriorityBreakdown
{
    [JsonPropertyName("immediate")]
    public int? Immediate { get; init; }

    [JsonPropertyName("planned")]
    public int? Planned { get; init; }

    [JsonPropertyName("preventive")]
    public int? Preventive { get; init; }

    [JsonPropertyName("none")]
    public int? None { get; init; }
}

public sealed class ZoneRecommendation
{
    [JsonPropertyName("zone_id")]
    public string? ZoneId { get; init; }

    [JsonPropertyName("intervention_priority")]
    public InterventionPriority? InterventionPriority { get; init; }

    [JsonPropertyName("condition_class")]
    public ConditionClass? ConditionClass { get; init; }

    [JsonPropertyName("tri_score")]
    public double? TriScore { get; init; }

    [JsonPropertyName("dominant_cause")]
    public DominantCause? DominantCause { get; init; }

    [JsonPropertyName("interventions")]
    public List<ZoneIntervention>? Interventions { get; init; }
}

public sealed class ZoneIntervention
{
    [JsonPropertyName("rank")]
    public int? Rank { get; init; }

    [JsonPropertyName("id")]
    public string? Id { get; init; }

    [JsonPropertyName("name_en")]
    public string? NameEn { get; init; }

    [JsonPropertyName("name_ar")]
    public string? NameAr { get; init; }

    [JsonPropertyName("targets")]
    public List<string>? Targets { get; init; }

    /// <summary>
    /// Pipeline-estimated cost for this zone/intervention. Must never be presented as a
    /// validated market quote and never merged with user-entered CostEstimate data.
    /// </summary>
    [JsonPropertyName("cost_egp_zone")]
    public decimal? CostEgpZone { get; init; }
}
