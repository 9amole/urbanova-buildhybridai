using System.Text.Json;
using System.Text.Json.Serialization;

namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Canonical effective scientific request: the validated submitted request with every documented
/// default materialized (BACKEND_API_SPEC.md §1) and every value strongly typed. Produced only
/// when the whole request is valid; it is not persisted and not hashed in this PR.
/// <para>
/// <see cref="SiteGeoJson"/> is the captured GeoJSON element exactly as submitted (Feature or
/// single-Feature FeatureCollection, never merged or reinterpreted). The parser clones it once
/// during materialization, so its lifetime is independent of the temporary <c>JsonDocument</c>;
/// the effective request shares that independent element instead of cloning again.
/// </para>
/// <para>
/// No project identifier, job identifier, request hash, idempotency metadata or schema version
/// is carried: none of them is part of the approved request contract.
/// </para>
/// </summary>
public sealed class PipelineAnalysisEffectiveRequest
{
    /// <summary>Validated site boundary GeoJSON (Feature or single-Feature FeatureCollection).</summary>
    [JsonPropertyName("site_geojson")]
    public JsonElement SiteGeoJson { get; init; }

    /// <summary>Validated grid cell size in metres (default 30).</summary>
    [JsonPropertyName("grid_resolution_m")]
    public double GridResolutionM { get; init; }

    /// <summary>Validated analysis year (default: the supplied UTC instant's year).</summary>
    [JsonPropertyName("analysis_year")]
    public int AnalysisYear { get; init; }

    /// <summary>Validated analysis month, 1-12 (default: the supplied UTC instant's month).</summary>
    [JsonPropertyName("analysis_month")]
    public int AnalysisMonth { get; init; }

    /// <summary>Validated clip-to-boundary flag (default false).</summary>
    [JsonPropertyName("clip_to_boundary")]
    public bool ClipToBoundary { get; init; }

    /// <summary>
    /// Always <c>null</c> in this PR: the field is reserved and non-null values are rejected.
    /// The type is deliberately <see cref="string"/> so the future authorized contract can
    /// carry a confidence value without changing the effective-request shape.
    /// </summary>
    [JsonPropertyName("data_confidence_override")]
    public string? DataConfidenceOverride { get; init; }
}
