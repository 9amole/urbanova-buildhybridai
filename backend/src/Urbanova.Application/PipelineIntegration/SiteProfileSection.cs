using System.Text.Json;
using System.Text.Json.Serialization;

namespace Urbanova.Application.PipelineIntegration;

/// <summary>Contract Object 1 — <c>site_profile</c>.</summary>
public sealed class SiteProfileSection
{
    [JsonPropertyName("site_id")]
    public string? SiteId { get; init; }

    [JsonPropertyName("site_name")]
    public string? SiteName { get; init; }

    [JsonPropertyName("governorate")]
    public string? Governorate { get; init; }

    [JsonPropertyName("district")]
    public string? District { get; init; }

    [JsonPropertyName("country")]
    public string? Country { get; init; }

    [JsonPropertyName("location")]
    public SiteLocation? Location { get; init; }

    [JsonPropertyName("site_metrics")]
    public SiteMetrics? SiteMetrics { get; init; }

    [JsonPropertyName("data_sources_used")]
    public List<string>? DataSourcesUsed { get; init; }

    [JsonPropertyName("analysis_date")]
    public DateTimeOffset? AnalysisDate { get; init; }

    /// <summary>Unknown additive members of this section.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalFields { get; init; }
}

public sealed class SiteLocation
{
    [JsonPropertyName("centroid_lat")]
    public double? CentroidLat { get; init; }

    [JsonPropertyName("centroid_lon")]
    public double? CentroidLon { get; init; }

    [JsonPropertyName("utm_zone")]
    public string? UtmZone { get; init; }

    [JsonPropertyName("utm_epsg")]
    public int? UtmEpsg { get; init; }

    [JsonPropertyName("bounding_box")]
    public GeoBoundingBox? BoundingBox { get; init; }
}

public sealed class SiteMetrics
{
    [JsonPropertyName("area_m2")]
    public double? AreaM2 { get; init; }

    [JsonPropertyName("area_ha")]
    public double? AreaHa { get; init; }

    [JsonPropertyName("perimeter_m")]
    public double? PerimeterM { get; init; }

    [JsonPropertyName("total_zones")]
    public int? TotalZones { get; init; }

    [JsonPropertyName("grid_resolution_m")]
    public double? GridResolutionM { get; init; }
}
