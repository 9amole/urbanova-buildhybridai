using Urbanova.Application.AiEngine.Contract2;

namespace Urbanova.Application.AiEngine;

/// <summary>
/// Transport-neutral E3 port for the private AI Engine Contract 2.0 analyse operation. Application-layer surface;
/// the concrete transport is an Infrastructure concern. No HttpClient, no ASP.NET, no persistence, no Worker, no
/// artifact storage. No automatic retries; no live-work orchestration; no production mock scenario.
/// <para>
/// Caller cancellation is rethrown unwrapped as <see cref="OperationCanceledException"/>; the configured client
/// safety timeout surfaces as <see cref="AiEngineAnalyseFailureKind.Timeout"/>; strict bounded request/response
/// handling and ErrorBody parsing happen in Infrastructure. Not connected to AnalysisJob execution in E3.
/// </para>
/// </summary>
internal interface IAiEngineAnalyseClient
{
    /// <summary>
    /// POST <c>/internal/v2/analyse</c>. Sends exactly one <c>X-Service-Key</c> and exactly one <c>X-Request-Id</c>;
    /// never sends <c>X-Mock-Scenario</c>. <paramref name="requestId"/> is the correlation authority; it must be
    /// validated and must match <c>request.request_id</c>, and the response <c>request_id</c> must match it.
    /// </summary>
    Task<AiContractAnalyseResponse> AnalyseAsync(
        AiAnalyseEnvelope request,
        string requestId,
        CancellationToken cancellationToken = default);
}
