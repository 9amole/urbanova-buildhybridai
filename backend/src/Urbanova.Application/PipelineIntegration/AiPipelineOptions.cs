namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Server-owned settings for the future Python analysis pipeline invocation (section
/// <c>AiPipeline</c>). These values are never accepted from an HTTP caller: the public analysis
/// request remains the closed six-field scientific contract (BACKEND_API_SPEC.md §1).
/// <para>
/// The fields mirror the non-secret subset of the Python <c>PipelineConfigSchema</c> that the
/// Backend can safely own: execution mode, cloud cover, hotspot classification thresholds and
/// HTTP retry/timeout settings. Credentials, TRI weights, circuit-breaker tuning and any
/// filesystem/output location are intentionally absent. There is no transport implementation or
/// DI registration for an actual pipeline client in this PR; only the validated options and the
/// pure request mapping exist.
/// </para>
/// <para>
/// Defaults are committed in <c>appsettings.json</c> and are validated at startup by
/// <see cref="AiPipelineOptionsValidator"/> through
/// <c>AddOptions&lt;AiPipelineOptions&gt;().ValidateOnStart()</c>. The class is mutable only so the
/// .NET configuration binder can populate it; mapping copies the values into an independent DTO.
/// </para>
/// </summary>
public sealed class AiPipelineOptions
{
    public const string SectionName = "AiPipeline";

    /// <summary>
    /// Execution mode. <see cref="AiPipelineMode.Proxy"/> is the safe default: it requires no
    /// satellite credentials and is the only mode that could run before AI/Data confirms the
    /// credentialed path.
    /// </summary>
    public AiPipelineMode Mode { get; set; } = AiPipelineMode.Proxy;

    /// <summary>Maximum accepted satellite cloud cover percentage (0-100 inclusive).</summary>
    public double CloudCoverMax { get; set; } = 20d;

    /// <summary>TRI percentile used for hotspot detection (50-99 inclusive).</summary>
    public double HotspotPercentile { get; set; } = 85d;

    /// <summary>Minimum TRI value for a hotspot (0-1 inclusive).</summary>
    public double HotspotMinTri { get; set; } = 0.50d;

    /// <summary>Maximum HTTP retry attempts per pipeline request (0-10 inclusive).</summary>
    public int HttpMaxRetries { get; set; } = 3;

    /// <summary>Per-request HTTP timeout in seconds (finite and greater than zero).</summary>
    public double HttpTimeoutSeconds { get; set; } = 30d;
}
