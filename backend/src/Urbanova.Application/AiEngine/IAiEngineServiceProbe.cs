namespace Urbanova.Application.AiEngine;

/// <summary>
/// Transport-neutral port for the two AI Engine probes. Health requires no service key; readiness
/// requires one. This is the Application-layer surface used by the Infrastructure
/// <see cref="AiEngineHttpProbeClient"/> implementation and by callers; only these two operations
/// exist in E1 — there is no work-route, retry or automatic-reconnect concept here.
/// </summary>
public interface IAiEngineServiceProbe
{
    /// <summary>
    /// GET /internal/health. Sends no X-Service-Key header.
    /// </summary>
    Task<AiEngineHealthResponse> GetHealthAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// GET /internal/ready. Sends exactly one X-Service-Key header.
    /// </summary>
    Task<AiEngineReadinessResponse> GetReadinessAsync(CancellationToken cancellationToken = default);
}
