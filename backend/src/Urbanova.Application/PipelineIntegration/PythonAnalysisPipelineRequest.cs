using System.Text.Json;
using System.Text.Json.Serialization;

namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Exact JSON body accepted by the Python <c>AnalysisRequestSchema</c> (pipeline runner 4.0).
/// This is an internal transport DTO, not the public Backend request: the public contract keeps
/// its six-field shape (<see cref="PipelineAnalysisRequest"/>) and is translated by
/// <see cref="PipelineRequestMapper"/>.
/// <para>
/// The six members are exactly <c>project_name</c>, <c>boundary_geojson</c>,
/// <c>analysis_year</c>, <c>analysis_month</c>, <c>description</c> and <c>config</c>. There is no
/// project id, job id, output path, request hash, credential, <c>clip_to_boundary</c>,
/// <c>data_confidence_override</c> or <c>include_satellite_pixels</c> member: the Python runner
/// takes the last value as a separate function argument, carried by
/// <see cref="PythonAnalysisPipelineInvocation.IncludeSatellitePixels"/>.
/// </para>
/// </summary>
public sealed class PythonAnalysisPipelineRequest
{
    /// <summary>
    /// Non-empty project label. The current Backend query surface cannot supply
    /// <c>Project.Name</c>, so the execution request uses the deterministic
    /// <c>Project-{projectId:D}</c> fallback.
    /// </summary>
    [JsonPropertyName("project_name")]
    public string ProjectName { get; init; } = string.Empty;

    /// <summary>
    /// Site boundary exactly as validated from the public <c>site_geojson</c>: a Feature or a
    /// single-Feature FeatureCollection, never merged or reinterpreted.
    /// </summary>
    [JsonPropertyName("boundary_geojson")]
    public JsonElement BoundaryGeoJson { get; init; }

    /// <summary>Analysis year, validated to 2013-2030 inclusive.</summary>
    [JsonPropertyName("analysis_year")]
    public int AnalysisYear { get; init; }

    /// <summary>Analysis month, validated to 1-12 inclusive.</summary>
    [JsonPropertyName("analysis_month")]
    public int AnalysisMonth { get; init; }

    /// <summary>
    /// Human-readable run description. The public request has no description member and this PR
    /// invents none, so the Python default (an empty string) is sent explicitly.
    /// </summary>
    [JsonPropertyName("description")]
    public string Description { get; init; } = string.Empty;

    /// <summary>Server-owned pipeline configuration (non-secret subset).</summary>
    [JsonPropertyName("config")]
    public PythonAnalysisPipelineConfig Config { get; init; } = new();
}
