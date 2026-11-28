using System.Text.Json.Serialization;

namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Transport envelope for one future Python pipeline invocation. It pairs the exact
/// <see cref="PythonAnalysisPipelineRequest"/> JSON body with the runner's separate
/// <c>include_satellite_pixels</c> argument, which is derived from
/// <see cref="AiPipelineOptions.Mode"/> and is not part of <c>AnalysisRequestSchema</c>.
/// <para>
/// <see cref="ClipToBoundary"/> is a Backend-side hint for the future adapter, not a Python wire
/// member: the current Python runner hardcodes <c>clip_to_boundary=False</c>. Keeping the value
/// here makes the gap explicit instead of silently discarding the validated public flag. The
/// property is ignored by JSON serialization; only <see cref="Request"/> is sent.
/// </para>
/// <para>
/// No credentials, output directory, job id, retry loop or transport implementation is part of
/// this envelope. The port (<see cref="IAnalysisPipelineClient"/>) remains transport-neutral and
/// has no implementation in this repository.
/// </para>
/// </summary>
public sealed class PythonAnalysisPipelineInvocation
{
    /// <summary>Exact body to serialize for <c>AnalysisRequestSchema</c>.</summary>
    public PythonAnalysisPipelineRequest Request { get; init; } = new();

    /// <summary>
    /// Value for the Python runner's separate <c>include_satellite_pixels</c> argument:
    /// <c>true</c> only in <see cref="AiPipelineMode.Satellite"/> mode.
    /// </summary>
    [JsonIgnore]
    public bool IncludeSatellitePixels { get; init; }

    /// <summary>
    /// Validated public clip flag, carried for a future adapter and never serialized into the
    /// Python body. The current Python runner fixes clipping to false.
    /// </summary>
    [JsonIgnore]
    public bool ClipToBoundary { get; init; }
}
