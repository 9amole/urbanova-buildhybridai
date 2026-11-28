using Microsoft.EntityFrameworkCore;
using Urbanova.Application.Projects;
using Urbanova.Domain;
using Urbanova.Domain.BusinessRules;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Auth.Ownership;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.Infrastructure.Projects;

/// <summary>
/// Project use cases. Ownership & RBAC are enforced here (defense in depth — controllers
/// additionally authorize via RBAC policies before calling in).
/// Deletes proceed in explicit dependency order because Project-child FKs are
/// RESTRICT (PRD §19: failures must never cascade-destroy project data).
/// </summary>
public sealed class ProjectService(AppDbContext db, IProjectAccessChecker accessChecker) : IProjectService
{
    public const int MaxPageSize = 100;

    public async Task<ProjectResponse> CreateAsync(Guid ownerId, CreateProjectRequest request, CancellationToken ct = default)
    {
        ProjectRules.ValidateName(request.Name);

        var companyId = await db.DomainUsers
            .Where(u => u.Id == ownerId)
            .Select(u => u.CompanyId)
            .FirstOrDefaultAsync(ct);

        var project = new Project
        {
            OwnerId = ownerId,
            CompanyId = companyId,
            Name = request.Name.Trim(),
            Description = request.Description?.Trim(),
            ProjectType = request.ProjectType?.Trim(),
            AnalysisObjective = request.AnalysisObjective?.Trim(),
            SyntheticData = request.SyntheticData,
            Status = ProjectStatus.Draft,
            CreatedBy = ownerId,
        };
        if (request.Site is not null)
            project.Site = ToSite(request.Site, ownerId);

        db.Projects.Add(project);
        await db.SaveChangesAsync(ct);
        return await LoadAsync(project.Id, ct)
            ?? throw ProjectException.NotFound(project.Id);
    }

    public async Task<PagedResult<ProjectResponse>> ListAsync(Guid ownerId, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

        // Keep the active-membership set separate from organization-wide administrative
        // access. An Editor/Viewer may list only explicitly shared projects and loses that
        // visibility immediately when the organization membership is revoked (BR 02/08).
        var activeMembershipCompanyIds = await db.OrganizationMemberships
            .Where(m => m.UserId == ownerId
                && m.Status == MembershipStatus.Active
                && m.Company != null
                && m.Company.Status == OrganizationStatus.Active)
            .Select(m => m.CompanyId)
            .ToListAsync(ct);

        var userCompanyIds = await db.OrganizationMemberships
            .Where(m => m.UserId == ownerId
                && m.Status == MembershipStatus.Active
                && m.Company != null
                && m.Company.Status == OrganizationStatus.Active
                && (m.Role == OrganizationRole.Owner || m.Role == OrganizationRole.Admin))
            .Select(m => m.CompanyId)
            .ToListAsync(ct);

        var query = db.Projects
            .Where(p => (p.CompanyId == null || p.Company!.Status == OrganizationStatus.Active)
                && (p.OwnerId == ownerId
                    || (p.Memberships.Any(m => m.UserId == ownerId)
                        && (!p.CompanyId.HasValue || activeMembershipCompanyIds.Contains(p.CompanyId.Value)))
                    || (p.CompanyId.HasValue && userCompanyIds.Contains(p.CompanyId.Value))))
            .OrderByDescending(p => p.CreatedAt)
            .ThenBy(p => p.Id);

        var total = await query.CountAsync(ct);
        var ids = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(p => p.Id)
            .ToListAsync(ct);

        if (ids.Count == 0)
        {
            return new PagedResult<ProjectResponse>(
                [], page, pageSize, total, (int)Math.Ceiling(total / (double)pageSize));
        }

        var filesCountMap = await db.EngineeringFiles
            .Where(f => ids.Contains(f.ProjectId))
            .GroupBy(f => f.ProjectId)
            .Select(g => new { ProjectId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.ProjectId, g => g.Count, ct);

        var scenariosCountMap = await db.Scenarios
            .Where(s => ids.Contains(s.ProjectId))
            .GroupBy(s => s.ProjectId)
            .Select(g => new { ProjectId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.ProjectId, g => g.Count, ct);

        var runsInfoMap = await db.AnalysisRuns
            .Where(r => ids.Contains(r.ProjectId))
            .GroupBy(r => r.ProjectId)
            .Select(g => new
            {
                ProjectId = g.Key,
                Count = g.Count(),
                HasCurrent = g.Any(r => r.Status == AnalysisStatus.Succeeded && r.IsCurrent)
            })
            .ToDictionaryAsync(g => g.ProjectId, ct);

        var reportsCountMap = await db.Reports
            .Where(r => ids.Contains(r.ProjectId))
            .GroupBy(r => r.ProjectId)
            .Select(g => new { ProjectId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.ProjectId, g => g.Count, ct);

        // Materialize before mapping: enum ToString() has no SQL translation.
        var projectEntities = await db.Projects
            .AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .Include(p => p.Site)
            .OrderByDescending(p => p.CreatedAt)
            .ThenBy(p => p.Id)
            .ToListAsync(ct);

        var items = projectEntities.Select(p =>
        {
            var summary = new ProjectAssociatedRecordsSummary(
                filesCountMap.GetValueOrDefault(p.Id, 0),
                scenariosCountMap.GetValueOrDefault(p.Id, 0),
                runsInfoMap.TryGetValue(p.Id, out var rInfo) ? rInfo.Count : 0,
                reportsCountMap.GetValueOrDefault(p.Id, 0),
                runsInfoMap.TryGetValue(p.Id, out var rInfo2) && rInfo2.HasCurrent);
            return ToResponse(p, summary);
        }).ToList();

        return new PagedResult<ProjectResponse>(
            items, page, pageSize, total, (int)Math.Ceiling(total / (double)pageSize));
    }

    public async Task<ProjectResponse> GetAsync(Guid ownerId, Guid id, CancellationToken ct = default)
    {
        var project = await db.Projects
            .AsNoTracking()
            .Include(p => p.Site)
            .SingleOrDefaultAsync(p => p.Id == id, ct)
            ?? throw ProjectException.NotFound(id);

        if (!await accessChecker.CanViewAsync(ownerId, id, ct))
            throw ProjectException.Forbidden();

        var summary = await GetSummaryAsync(id, ct);
        return ToResponse(project, summary);
    }

    public async Task<ProjectReadinessResponse> CheckReadinessAsync(Guid callerId, Guid projectId, CancellationToken ct = default)
    {
        var project = await db.Projects
            .AsNoTracking()
            .Include(p => p.Site)
            .SingleOrDefaultAsync(p => p.Id == projectId, ct)
            ?? throw ProjectException.NotFound(projectId);

        if (!await accessChecker.CanViewAsync(callerId, projectId, ct))
            throw ProjectException.Forbidden();

        var files = await db.EngineeringFiles
            .Where(f => f.ProjectId == projectId)
            .OrderByDescending(f => f.CreatedAt)
            .Select(f => new FileSummaryDto(
                f.Id,
                f.FileName,
                f.ValidationStatus.ToString(),
                f.CreatedAt))
            .ToListAsync(ct);

        var hasValidSite = project.Site is not null
            && project.Site.Latitude.HasValue
            && project.Site.Longitude.HasValue
            && project.Site.Latitude.Value >= -90.0 && project.Site.Latitude.Value <= 90.0
            && project.Site.Longitude.Value >= -180.0 && project.Site.Longitude.Value <= 180.0;

        var hasValidFile = files.Any(f => string.Equals(f.ValidationStatus, FileValidationStatus.Valid.ToString(), StringComparison.OrdinalIgnoreCase));

        var analysisRuns = await db.AnalysisRuns
            .Where(r => r.ProjectId == projectId)
            .Select(r => new { r.Status, r.IsCurrent })
            .ToListAsync(ct);

        var hasCurrentAnalysis = analysisRuns.Any(r => r.Status == AnalysisStatus.Succeeded && r.IsCurrent);
        var hasStaleAnalysis = analysisRuns.Any(r => r.Status == AnalysisStatus.Succeeded && !r.IsCurrent);

        var missingInputs = new List<string>();
        var warnings = new List<string>();

        if (!hasValidSite)
        {
            missingInputs.Add("Site coordinates (valid Latitude and Longitude) are required for analysis.");
        }

        if (!hasValidFile)
        {
            missingInputs.Add("At least one validated engineering file is required before running analysis.");
        }

        if (hasStaleAnalysis && !hasCurrentAnalysis)
        {
            warnings.Add("Project site definition was modified after previous analysis runs. Existing analysis results are stale and a new analysis run is recommended.");
        }

        var isReady = hasValidSite && hasValidFile;

        return new ProjectReadinessResponse(
            project.Id,
            isReady,
            hasValidSite,
            hasValidFile,
            hasCurrentAnalysis,
            missingInputs,
            warnings,
            files);
    }

    public async Task<ProjectResponse> UpdateAsync(Guid ownerId, Guid id, UpdateProjectRequest request, CancellationToken ct = default)
    {
        ProjectRules.ValidateName(request.Name);

        var project = await db.Projects
            .Include(p => p.Site)
            .SingleOrDefaultAsync(p => p.Id == id, ct)
            ?? throw ProjectException.NotFound(id);

        if (!await accessChecker.CanEditAsync(ownerId, id, ct))
            throw ProjectException.Forbidden();

        // Optimistic concurrency: mismatch with the Get-provided RowVersion → 409.
        db.Entry(project).Property(p => p.RowVersion).OriginalValue = request.RowVersion;

        project.Name = request.Name.Trim();
        project.Description = request.Description?.Trim();
        project.ProjectType = request.ProjectType?.Trim();
        project.AnalysisObjective = request.AnalysisObjective?.Trim();
        project.SyntheticData = request.SyntheticData;

        if (request.Status is not null)
        {
            if (!Enum.TryParse<ProjectStatus>(request.Status, ignoreCase: true, out var status))
                throw new ArgumentException($"Unknown project status '{request.Status}'.", nameof(request));
            project.Status = status;
        }

        var siteChanged = false;
        if (request.Site is not null)
        {
            if (project.Site is null)
            {
                project.Site = ToSite(request.Site, ownerId);
                project.Site.ProjectId = project.Id;
                db.Entry(project.Site).State = EntityState.Added;
                siteChanged = true;
            }
            else
            {
                var normalizedNewCrs = string.IsNullOrWhiteSpace(request.Site.Crs) ? "EPSG:4326" : request.Site.Crs!.Trim();
                siteChanged = project.Site.Latitude != request.Site.Latitude
                    || project.Site.Longitude != request.Site.Longitude
                    || project.Site.BoundaryGeoJson != request.Site.BoundaryGeoJson
                    || project.Site.Crs != normalizedNewCrs;

                ApplySite(project.Site, request.Site);
            }
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw ProjectException.ConcurrencyConflict(ex);
        }

        // If site geometry or coordinates changed, invalidate existing analysis runs as stale (PM FR 007 / PM TC 011).
        if (siteChanged)
        {
            await db.AnalysisRuns
                .Where(r => r.ProjectId == id && r.Status == AnalysisStatus.Succeeded && r.IsCurrent)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.IsCurrent, false), ct);
        }

        db.ChangeTracker.Clear();
        return await LoadAsync(id, ct) ?? throw ProjectException.NotFound(id);
    }

    public async Task DeleteAsync(Guid ownerId, Guid id, CancellationToken ct = default)
    {
        var exists = await db.Projects.AnyAsync(p => p.Id == id, ct);
        if (!exists)
            throw ProjectException.NotFound(id);

        if (!await accessChecker.CanAdminAsync(ownerId, id, ct))
            throw ProjectException.Forbidden();

        // Explicit dependency order (all FKs RESTRICT except Site/Result cascades),
        // executed atomically: a mid-sequence failure rolls back instead of leaving
        // a partially destroyed project. Runs inside the execution strategy because
        // EnableRetryOnFailure forbids raw user-initiated transactions.
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.Reports.Where(r => r.ProjectId == id).ExecuteDeleteAsync(ct);
            await db.Recommendations.Where(r => r.ProjectId == id).ExecuteDeleteAsync(ct);
            await db.CostEstimates.Where(c => c.ProjectId == id).ExecuteDeleteAsync(ct);
            // Alternatives reference baselines (self-FK RESTRICT): delete children first.
            await db.Scenarios.Where(s => s.ProjectId == id && s.ParentScenarioId != null).ExecuteDeleteAsync(ct);
            await db.Scenarios.Where(s => s.ProjectId == id).ExecuteDeleteAsync(ct);
            // Results cascade from runs at the DB level; runs' ScenarioId/FileId are SET NULL.
            await db.AnalysisRuns.Where(r => r.ProjectId == id).ExecuteDeleteAsync(ct);
            // Pipeline job results cascade from jobs at the DB level.
            await db.AnalysisJobs.Where(j => j.ProjectId == id).ExecuteDeleteAsync(ct);
            await db.EngineeringFiles.Where(f => f.ProjectId == id).ExecuteDeleteAsync(ct);
            await db.Sites.Where(s => s.ProjectId == id).ExecuteDeleteAsync(ct);
            await db.Projects.Where(p => p.Id == id).ExecuteDeleteAsync(ct);
            await tx.CommitAsync(ct);
        });
    }

    private async Task<ProjectResponse?> LoadAsync(Guid id, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var project = await db.Projects
            .AsNoTracking()
            .Where(p => p.Id == id)
            .Include(p => p.Site)
            .SingleOrDefaultAsync(ct);
        if (project is null) return null;

        var summary = await GetSummaryAsync(id, ct);
        return ToResponse(project, summary);
    }

    private async Task<ProjectAssociatedRecordsSummary> GetSummaryAsync(Guid projectId, CancellationToken ct)
    {
        var filesCount = await db.EngineeringFiles.CountAsync(f => f.ProjectId == projectId, ct);
        var scenariosCount = await db.Scenarios.CountAsync(s => s.ProjectId == projectId, ct);
        var reportsCount = await db.Reports.CountAsync(r => r.ProjectId == projectId, ct);

        var runsInfo = await db.AnalysisRuns
            .Where(r => r.ProjectId == projectId)
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Count = g.Count(),
                HasCurrent = g.Any(r => r.Status == AnalysisStatus.Succeeded && r.IsCurrent)
            })
            .FirstOrDefaultAsync(ct);

        var runsCount = runsInfo?.Count ?? 0;
        var hasCurrent = runsInfo?.HasCurrent ?? false;

        return new ProjectAssociatedRecordsSummary(filesCount, scenariosCount, runsCount, reportsCount, hasCurrent);
    }

    private static Site ToSite(SiteInput input, Guid ownerId) => new()
    {
        Address = input.Address?.Trim(),
        City = input.City?.Trim(),
        Country = input.Country?.Trim(),
        Latitude = input.Latitude,
        Longitude = input.Longitude,
        BoundaryGeoJson = input.BoundaryGeoJson,
        Crs = string.IsNullOrWhiteSpace(input.Crs) ? "EPSG:4326" : input.Crs!.Trim(),
        AreaM2 = input.AreaM2,
        CreatedBy = ownerId,
    };

    private static void ApplySite(Site site, SiteInput input)
    {
        site.Address = input.Address?.Trim();
        site.City = input.City?.Trim();
        site.Country = input.Country?.Trim();
        site.Latitude = input.Latitude;
        site.Longitude = input.Longitude;
        site.BoundaryGeoJson = input.BoundaryGeoJson;
        site.Crs = string.IsNullOrWhiteSpace(input.Crs) ? "EPSG:4326" : input.Crs!.Trim();
        site.AreaM2 = input.AreaM2;
    }

    private static ProjectResponse ToResponse(Project p, ProjectAssociatedRecordsSummary? summary = null) => new(
        p.Id,
        p.OwnerId,
        p.Name,
        p.Description,
        p.Status.ToString(),
        p.CreatedAt,
        p.UpdatedAt,
        p.RowVersion,
        p.Site is null ? null : new SiteResponse(
            p.Site.Id,
            p.Site.Address,
            p.Site.Latitude,
            p.Site.Longitude,
            p.Site.BoundaryGeoJson,
            p.Site.Crs,
            p.Site.AreaM2,
            p.Site.City,
            p.Site.Country),
        p.ProjectType,
        p.AnalysisObjective,
        summary,
        p.ScientificProjectId,
        p.SyntheticData);
}
