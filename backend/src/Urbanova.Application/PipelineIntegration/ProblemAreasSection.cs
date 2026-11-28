using System.Text.Json;
using System.Text.Json.Serialization;

namespace Urbanova.Application.PipelineIntegration;

/// <summary>Contract Object 4 — <c>problem_areas</c>.</summary>
public sealed class ProblemAreasSection
{
    [JsonPropertyName("summary")]
    public ProblemAreasSummary? Summary { get; init; }

    [JsonPropertyName("hotspot_clusters")]
    public List<HotspotCluster>? HotspotClusters { get; init; }

    [JsonPropertyName("top_individual_zones")]
    public List<TopIndividualZone>? TopIndividualZones { get; init; }

    /// <summary>Unknown additive members of this section.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalFields { get; init; }
}

public sealed class ProblemAreasSummary
{
    [JsonPropertyName("total_hotspot_zones")]
    public int? TotalHotspotZones { get; init; }

    [JsonPropertyName("total_problem_zones")]
    public int? TotalProblemZones { get; init; }

    [JsonPropertyName("total_moderate_zones")]
    public int? TotalModerateZones { get; init; }

    [JsonPropertyName("hotspot_cluster_count")]
    public int? HotspotClusterCount { get; init; }

    [JsonPropertyName("hotspot_total_area_m2")]
    public double? HotspotTotalAreaM2 { get; init; }

    [JsonPropertyName("hotspot_pct_of_site")]
    public double? HotspotPctOfSite { get; init; }
}

public sealed class HotspotCluster
{
    [JsonPropertyName("cluster_id")]
    public int? ClusterId { get; init; }

    [JsonPropertyName("cluster_rank")]
    public int? ClusterRank { get; init; }

    [JsonPropertyName("zone_count")]
    public int? ZoneCount { get; init; }

    [JsonPropertyName("zone_ids")]
    public List<string>? ZoneIds { get; init; }

    [JsonPropertyName("tri_stats")]
    public ClusterTriStats? TriStats { get; init; }

    [JsonPropertyName("primary_cause")]
    public DominantCause? PrimaryCause { get; init; }

    [JsonPropertyName("bounding_box")]
    public GeoBoundingBox? BoundingBox { get; init; }

    [JsonPropertyName("centroid")]
    public GeoPoint? Centroid { get; init; }

    [JsonPropertyName("total_area_m2")]
    public double? TotalAreaM2 { get; init; }
}

public sealed class ClusterTriStats
{
    [JsonPropertyName("mean")]
    public double? Mean { get; init; }

    [JsonPropertyName("max")]
    public double? Max { get; init; }

    [JsonPropertyName("min")]
    public double? Min { get; init; }
}

public sealed class TopIndividualZone
{
    [JsonPropertyName("zone_id")]
    public string? ZoneId { get; init; }

    [JsonPropertyName("tri_score")]
    public double? TriScore { get; init; }

    [JsonPropertyName("condition_class")]
    public ConditionClass? ConditionClass { get; init; }

    [JsonPropertyName("is_hotspot")]
    public bool? IsHotspot { get; init; }

    [JsonPropertyName("cluster_id")]
    public int? ClusterId { get; init; }

    [JsonPropertyName("cluster_rank")]
    public int? ClusterRank { get; init; }

    [JsonPropertyName("centroid")]
    public GeoPoint? Centroid { get; init; }

    [JsonPropertyName("dominant_cause")]
    public DominantCause? DominantCause { get; init; }

    [JsonPropertyName("dominant_cause_label")]
    public string? DominantCauseLabel { get; init; }

    [JsonPropertyName("intervention_priority")]
    public InterventionPriority? InterventionPriority { get; init; }
}
