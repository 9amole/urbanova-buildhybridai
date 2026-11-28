using System.Text.Json.Serialization;

namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Exact non-secret subset of the Python <c>PipelineConfigSchema</c> that the Backend owns and
/// sends in the nested <c>config</c> member of <c>AnalysisRequestSchema</c>.
/// <para>
/// Deliberately absent: Earthdata/Copernicus credentials, TRI weights, circuit-breaker thresholds
/// and cooldowns, output directories, job identifiers and any file path. Those values are never
/// accepted from the public request and must never be placed in this DTO.
/// </para>
/// <para>
/// The type is a plain transport DTO in the Application layer: it carries no HTTP client,
/// process, container or persistence concept. A future transport adapter serializes it; no
/// adapter is implemented in this PR.
/// </para>
/// </summary>
public sealed class PythonAnalysisPipelineConfig
{
    /// <summary>Grid cell size in metres, mapped from the public <c>grid_resolution_m</c>.</summary>
    [JsonPropertyName("cell_size_m")]
    public double CellSizeM { get; init; }

    /// <summary>Maximum satellite cloud cover percentage (server-owned options).</summary>
    [JsonPropertyName("cloud_cover_max")]
    public double CloudCoverMax { get; init; }

    /// <summary>TRI hotspot percentile (server-owned options).</summary>
    [JsonPropertyName("hotspot_percentile")]
    public double HotspotPercentile { get; init; }

    /// <summary>Minimum TRI value for a hotspot (server-owned options).</summary>
    [JsonPropertyName("hotspot_min_tri")]
    public double HotspotMinTri { get; init; }

    /// <summary>Maximum HTTP retry attempts per pipeline request (server-owned options).</summary>
    [JsonPropertyName("http_max_retries")]
    public int HttpMaxRetries { get; init; }

    /// <summary>Per-request HTTP timeout in seconds (server-owned options).</summary>
    [JsonPropertyName("http_timeout_s")]
    public double HttpTimeoutS { get; init; }
}
