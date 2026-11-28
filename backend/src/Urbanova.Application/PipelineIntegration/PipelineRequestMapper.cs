namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Pure, deterministic mapping from the validated public Backend request to the Python runner's
/// <c>AnalysisRequestSchema</c> body plus its separate <c>include_satellite_pixels</c> argument.
/// <para>
/// The mapper performs no I/O, reads no clock or environment, creates no job, persists nothing,
/// logs nothing and invokes no transport. It copies values only; the source effective request and
/// options are never mutated and the returned DTOs are independent.
/// </para>
/// <para>
/// Deliberate non-mappings, documented in <c>backend/docs/AI_PIPELINE_INTEGRATION.md</c>:
/// <c>clip_to_boundary</c> has no Python request member (the runner hardcodes false) and is
/// carried only as a non-serialized invocation hint; <c>data_confidence_override</c> is null-only
/// and not forwarded; <c>include_satellite_pixels</c> is mode-derived and is not part of the body.
/// </para>
/// </summary>
public static class PipelineRequestMapper
{
    /// <summary>
    /// Maps one internal execution request. Throws only for programmer misuse (a missing
    /// argument); it never throws for validated client data.
    /// </summary>
    public static PythonAnalysisPipelineInvocation Map(PipelineAnalysisExecutionRequest executionRequest)
    {
        ArgumentNullException.ThrowIfNull(executionRequest);

        var effective = executionRequest.EffectiveRequest;
        var options = executionRequest.Options;

        return new PythonAnalysisPipelineInvocation
        {
            Request = new PythonAnalysisPipelineRequest
            {
                ProjectName = executionRequest.ProjectName,
                BoundaryGeoJson = effective.SiteGeoJson,
                AnalysisYear = effective.AnalysisYear,
                AnalysisMonth = effective.AnalysisMonth,
                Description = string.Empty,
                Config = new PythonAnalysisPipelineConfig
                {
                    CellSizeM = effective.GridResolutionM,
                    CloudCoverMax = options.CloudCoverMax,
                    HotspotPercentile = options.HotspotPercentile,
                    HotspotMinTri = options.HotspotMinTri,
                    HttpMaxRetries = options.HttpMaxRetries,
                    HttpTimeoutS = options.HttpTimeoutSeconds,
                },
            },
            IncludeSatellitePixels = options.Mode == AiPipelineMode.Satellite,
            ClipToBoundary = effective.ClipToBoundary,
        };
    }
}
