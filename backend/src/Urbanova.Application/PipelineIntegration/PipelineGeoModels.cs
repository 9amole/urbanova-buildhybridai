using System.Text.Json.Serialization;

namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// WGS84 (EPSG:4326) bounding box. Used by <c>site_profile.location.bounding_box</c> and
/// <c>problem_areas.hotspot_clusters[].bounding_box</c>; key order differs in the contract
/// samples, the keys themselves do not.
/// </summary>
public sealed class GeoBoundingBox
{
    [JsonPropertyName("min_lon")]
    public double? MinLon { get; init; }

    [JsonPropertyName("min_lat")]
    public double? MinLat { get; init; }

    [JsonPropertyName("max_lon")]
    public double? MaxLon { get; init; }

    [JsonPropertyName("max_lat")]
    public double? MaxLat { get; init; }
}

/// <summary>WGS84 (EPSG:4326) point (centroids in problem_areas).</summary>
public sealed class GeoPoint
{
    [JsonPropertyName("lat")]
    public double? Lat { get; init; }

    [JsonPropertyName("lon")]
    public double? Lon { get; init; }
}
