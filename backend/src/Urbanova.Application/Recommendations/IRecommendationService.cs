namespace Urbanova.Application.Recommendations;

/// <summary>
/// Recommendation use cases (Phase 10). Generation is deterministic per run and
/// insert-only: rows are stored once per immutable run and reused, so repeated calls
/// return the same set rather than refreshing or replacing it.
/// </summary>
public interface IRecommendationService
{
    Task<IReadOnlyList<RecommendationResponse>> GetForProjectAsync(
        Guid ownerId, Guid projectId, Guid? runId, CancellationToken ct = default);
}
