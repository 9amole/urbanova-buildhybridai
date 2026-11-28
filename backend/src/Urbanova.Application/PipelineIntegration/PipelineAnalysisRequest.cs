using System.Text.Json;
using System.Text.Json.Serialization;

namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Submitted scientific analysis request (BACKEND_API_SPEC.md §1). Transport-neutral: this
/// model is produced by the strict request parser (<c>PipelineRequestJson</c>), never by
/// ASP.NET Core model binding, and it is neither persisted nor hashed in this PR.
/// <para>
/// Every member captures the submitted JSON value as a cloned <see cref="JsonElement"/> so
/// field validation can distinguish an absent member
/// (<see cref="JsonValueKind.Undefined"/>) from an explicit <c>null</c>, and a wrong JSON type
/// from an out-of-range value, without throwing or silently coercing. The fully typed,
/// defaulted representation is <see cref="PipelineAnalysisEffectiveRequest"/>.
/// </para>
/// <para>
/// The scientific request is closed: unknown root members are rejected by the parser and there
/// is deliberately no <c>JsonExtensionData</c> member here. Unknown members <em>inside</em>
/// <c>site_geojson</c> are preserved verbatim in the captured element; they are never treated as
/// authoritative request fields.
/// </para>
/// </summary>
public sealed class PipelineAnalysisRequest
{
    /// <summary>
    /// GeoJSON Feature or single-Feature FeatureCollection describing the site boundary
    /// (Polygon/MultiPolygon, WGS84). <c>Undefined</c> when the member is absent, <c>Null</c>
    /// when submitted as JSON <c>null</c>; both are invalid.
    /// </summary>
    [JsonPropertyName("site_geojson")]
    public JsonElement SiteGeoJson { get; init; }

    /// <summary>Analysis grid cell size in metres; absent or explicit null defaults to 30.</summary>
    [JsonPropertyName("grid_resolution_m")]
    public JsonElement GridResolutionM { get; init; }

    /// <summary>Year for the satellite scene search; absent or explicit null defaults to the current UTC year.</summary>
    [JsonPropertyName("analysis_year")]
    public JsonElement AnalysisYear { get; init; }

    /// <summary>Analysis month (1-12); absent or explicit null defaults to the current UTC month.</summary>
    [JsonPropertyName("analysis_month")]
    public JsonElement AnalysisMonth { get; init; }

    /// <summary>Whether to clip grid cells to the site polygon edge; absent or explicit null defaults to false.</summary>
    [JsonPropertyName("clip_to_boundary")]
    public JsonElement ClipToBoundary { get; init; }

    /// <summary>
    /// Reserved confidence override. Null-only in this PR: every non-null value is rejected
    /// with <see cref="PipelineRequestValidationCodes.ConfidenceOverrideForbidden"/> until
    /// authorization semantics are approved. No HIGH/MEDIUM/LOW value is accepted today.
    /// </summary>
    [JsonPropertyName("data_confidence_override")]
    public JsonElement DataConfidenceOverride { get; init; }
}
