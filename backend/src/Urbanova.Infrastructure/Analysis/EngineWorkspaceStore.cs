using Microsoft.EntityFrameworkCore;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.Infrastructure.Analysis;

/// <summary>What the workspace needs to know about the .NET project.</summary>
internal sealed record EngineProjectInfo(
    Guid ProjectId, string Name, double? Latitude, double? Longitude, string? BoundaryGeoJson, string? City, string? Country);

/// <summary>Persistence port of <see cref="EngineWorkspaceService"/> (EF in production, in-memory in unit tests).</summary>
internal interface IEngineWorkspaceStore
{
    Task<EngineProjectInfo?> GetProjectAsync(Guid projectId, CancellationToken ct);

    /// <summary>The workspace row, or null when none was written yet. Read-only snapshot.</summary>
    Task<EngineWorkspace?> LoadAsync(Guid projectId, CancellationToken ct);

    /// <summary>
    /// Loads (or creates) the row, applies <paramref name="mutate"/> and saves. On a concurrency conflict (another
    /// request saved in between) it reloads and applies <paramref name="mutate"/> again, so each request changes only
    /// the columns it owns on top of the latest row.
    /// </summary>
    Task<EngineWorkspace> UpdateAsync(Guid projectId, Action<EngineWorkspace> mutate, CancellationToken ct);
}

internal sealed class EfEngineWorkspaceStore(AppDbContext db) : IEngineWorkspaceStore
{
    private const int MaxConflictRetries = 3;

    public Task<EngineProjectInfo?> GetProjectAsync(Guid projectId, CancellationToken ct) =>
        db.Projects.AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => new EngineProjectInfo(
                p.Id, p.Name,
                p.Site != null ? p.Site.Latitude : null,
                p.Site != null ? p.Site.Longitude : null,
                p.Site != null ? p.Site.BoundaryGeoJson : null,
                p.Site != null ? p.Site.City : null,
                p.Site != null ? p.Site.Country : null))
            .FirstOrDefaultAsync(ct);

    public Task<EngineWorkspace?> LoadAsync(Guid projectId, CancellationToken ct) =>
        db.EngineWorkspaces.AsNoTracking().FirstOrDefaultAsync(w => w.ProjectId == projectId, ct);

    public async Task<EngineWorkspace> UpdateAsync(Guid projectId, Action<EngineWorkspace> mutate, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var row = await db.EngineWorkspaces.FirstOrDefaultAsync(w => w.ProjectId == projectId, ct);
            if (row is null)
            {
                row = new EngineWorkspace { ProjectId = projectId };
                db.EngineWorkspaces.Add(row);
            }

            mutate(row);
            row.UpdatedAt = DateTimeOffset.UtcNow;

            try
            {
                await db.SaveChangesAsync(ct);
                return row;
            }
            catch (DbUpdateException) when (attempt < MaxConflictRetries)
            {
                // DbUpdateConcurrencyException (RowVersion), or a unique-index race on the first insert.
                db.ChangeTracker.Clear();
            }
        }
    }
}
