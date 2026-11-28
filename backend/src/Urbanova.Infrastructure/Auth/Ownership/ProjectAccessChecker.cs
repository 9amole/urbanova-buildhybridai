using Microsoft.EntityFrameworkCore;
using Urbanova.Domain;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.Infrastructure.Auth.Ownership;

/// <summary>
/// Ownership &amp; RBAC access checks used by controllers, services, and authorization handlers.
/// Implements project-level permissions (Owner, Org Admin, Editor, Viewer).
/// </summary>
public interface IProjectAccessChecker
{
    Task<bool> IsOwnerAsync(Guid userId, Guid projectId, CancellationToken ct = default);
    Task<bool> CanViewAsync(Guid userId, Guid projectId, CancellationToken ct = default);
    Task<bool> CanEditAsync(Guid userId, Guid projectId, CancellationToken ct = default);
    Task<bool> CanAdminAsync(Guid userId, Guid projectId, CancellationToken ct = default);
}

public sealed class ProjectAccessChecker(AppDbContext db) : IProjectAccessChecker
{
    public Task<bool> IsOwnerAsync(Guid userId, Guid projectId, CancellationToken ct = default) =>
        db.Projects.AnyAsync(p => p.Id == projectId && p.OwnerId == userId, ct);

    public async Task<bool> CanAdminAsync(Guid userId, Guid projectId, CancellationToken ct = default)
    {
        if (!await IsUserActiveAsync(userId, ct)) return false;

        var project = await db.Projects.AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => new { p.OwnerId, p.CompanyId })
            .FirstOrDefaultAsync(ct);
        if (project is null) return false;

        // A suspended/archived organization grants no member access, regardless of role.
        if (project.CompanyId.HasValue && !await IsOrganizationActiveAsync(project.CompanyId.Value, ct))
            return false;

        // 1. Direct project owner
        if (project.OwnerId == userId) return true;

        // 2. Active organization Owner or Admin
        if (project.CompanyId.HasValue)
        {
            return await db.OrganizationMemberships.AnyAsync(m =>
                m.CompanyId == project.CompanyId.Value &&
                m.UserId == userId &&
                m.Status == MembershipStatus.Active &&
                (m.Role == OrganizationRole.Owner || m.Role == OrganizationRole.Admin), ct);
        }

        return false;
    }

    public async Task<bool> CanEditAsync(Guid userId, Guid projectId, CancellationToken ct = default)
    {
        if (await CanAdminAsync(userId, projectId, ct)) return true;
        if (!await IsUserActiveAsync(userId, ct)) return false;

        var companyId = await db.Projects.AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => p.CompanyId)
            .FirstOrDefaultAsync(ct);

        // A suspended/archived organization grants no access to its projects.
        if (companyId.HasValue && !await IsOrganizationActiveAsync(companyId.Value, ct))
            return false;

        // If user's membership in the owning organization is revoked, deny access.
        if (companyId.HasValue && await IsOrganizationMembershipRevokedAsync(companyId.Value, userId, ct))
            return false;

        // 3. Project Editor
        return await db.ProjectMemberships.AnyAsync(m =>
            m.ProjectId == projectId &&
            m.UserId == userId &&
            m.Role == ProjectRole.Editor, ct);
    }

    public async Task<bool> CanViewAsync(Guid userId, Guid projectId, CancellationToken ct = default)
    {
        if (await CanEditAsync(userId, projectId, ct)) return true;
        if (!await IsUserActiveAsync(userId, ct)) return false;

        var companyId = await db.Projects.AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => p.CompanyId)
            .FirstOrDefaultAsync(ct);

        // A suspended/archived organization grants no access to its projects.
        if (companyId.HasValue && !await IsOrganizationActiveAsync(companyId.Value, ct))
            return false;

        // If user's membership in the owning organization is revoked, deny access.
        if (companyId.HasValue && await IsOrganizationMembershipRevokedAsync(companyId.Value, userId, ct))
            return false;

        // 4. Project Viewer (or Editor, already covered above)
        return await db.ProjectMemberships.AnyAsync(m =>
            m.ProjectId == projectId &&
            m.UserId == userId &&
            (m.Role == ProjectRole.Editor || m.Role == ProjectRole.Viewer), ct);
    }

    private Task<bool> IsOrganizationMembershipRevokedAsync(Guid companyId, Guid userId, CancellationToken ct) =>
        db.OrganizationMemberships.AnyAsync(m =>
            m.CompanyId == companyId &&
            m.UserId == userId &&
            m.Status == MembershipStatus.Revoked, ct);

    private Task<bool> IsOrganizationActiveAsync(Guid companyId, CancellationToken ct) =>
        db.Companies.AnyAsync(c => c.Id == companyId && c.Status == OrganizationStatus.Active, ct);

    private async Task<bool> IsUserActiveAsync(Guid userId, CancellationToken ct)
    {
        var status = await db.Users
            .Where(u => u.Id == userId)
            .Select(u => (AccountStatus?)u.Status)
            .FirstOrDefaultAsync(ct);

        // A missing Identity row is tolerated: legacy/system owners and direct service
        // calls address users by id without an authenticated account. An existing
        // Identity row MUST be Active (PR #1 security requirement: suspended/deactivated
        // accounts forfeit project access immediately).
        return status is null || status == AccountStatus.Active;
    }
}
