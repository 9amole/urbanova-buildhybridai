namespace Urbanova.Application.Projects;

/// <summary>
/// Project use cases. Every method is caller-scoped: pass the caller's user id and
/// the service throws <see cref="ProjectException"/> (NOT_FOUND / FORBIDDEN) as appropriate.
/// </summary>
public interface IProjectService
{
    Task<ProjectResponse> CreateAsync(Guid ownerId, CreateProjectRequest request, CancellationToken ct = default);

    Task<PagedResult<ProjectResponse>> ListAsync(Guid ownerId, int page, int pageSize, CancellationToken ct = default);

    Task<ProjectResponse> GetAsync(Guid ownerId, Guid id, CancellationToken ct = default);

    Task<ProjectResponse> UpdateAsync(Guid ownerId, Guid id, UpdateProjectRequest request, CancellationToken ct = default);

    Task DeleteAsync(Guid ownerId, Guid id, CancellationToken ct = default);

    /// <summary>
    /// Evaluates analysis readiness for a project using the Analysis Engine's requirements (PM FR 006).
    /// Checks site coordinates/boundary, valid engineering file presence, and staleness of prior runs.
    /// </summary>
    Task<ProjectReadinessResponse> CheckReadinessAsync(Guid callerId, Guid projectId, CancellationToken ct = default);
}
