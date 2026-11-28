using Urbanova.Domain.Analysis;

namespace Urbanova.Application.Analysis;

/// <summary>
/// Environmental analysis orchestration use cases (AE FR 001 - AE FR 021).
/// Supports readiness checks, idempotent deterministic runs, type registry, and scenario execution.
/// </summary>
public interface IAnalysisService
{
    Task<(AnalysisRunResponse Response, bool IsNew)> RunAsync(
        Guid ownerId, Guid projectId, AnalyzeRequest request, CancellationToken ct = default);

    Task<(AnalysisRunResponse Response, bool IsNew)> RunForScenarioAsync(
        Guid ownerId, Guid scenarioId, Guid? fileIdOverride, CancellationToken ct = default);

    Task<AnalysisRunResponse> GetAsync(
        Guid ownerId, Guid runId, CancellationToken ct = default);

    Task<IReadOnlyList<AnalysisRunResponse>> ListRunsAsync(
        Guid ownerId, Guid projectId, CancellationToken ct = default);

    Task<AnalysisReadinessDto> CheckReadinessAsync(
        Guid ownerId, Guid projectId, string? analysisType, Guid? fileId,
        Dictionary<string, double>? parameters = null, CancellationToken ct = default);

    Task<IReadOnlyList<AnalysisTypeDescriptor>> GetSupportedTypesAsync(
        CancellationToken ct = default);
}
