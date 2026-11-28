using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Urbanova.Application.Organizations;
using Urbanova.Application.Platform;
using Urbanova.Domain;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.Infrastructure.Platform;

/// <summary>
/// Explicitly scoped platform administration. The role is verified against the persisted
/// account flag on every call (defense in depth behind the PlatformAdmin policy), every
/// operation is audited, and no method exposes project content, files or analysis results.
/// </summary>
public sealed class PlatformAdminService(
    AppDbContext db,
    IAuditLogService audit,
    IHttpContextAccessor httpContext) : IPlatformAdminService
{
    public async Task<IReadOnlyList<PlatformOrganizationResponse>> ListOrganizationsAsync(
        Guid callerId, CancellationToken ct = default)
    {
        await EnsurePlatformAdminAsync(callerId, ct);

        var organizations = await db.Companies
            .AsNoTracking()
            .OrderBy(c => c.Name)
            .Select(c => new PlatformOrganizationResponse(
                c.Id,
                c.Name,
                c.Status,
                c.SubscriptionPlan,
                c.OwnerId,
                c.Memberships.Count(m => m.Status == MembershipStatus.Active),
                c.CreatedAt))
            .ToListAsync(ct);

        // Exceptional access is auditable even when read-only. Metadata only — never content.
        await audit.RecordAsync(
            callerId,
            companyId: null,
            targetResourceId: null,
            "PLATFORM_ORGANIZATIONS_VIEWED",
            "Company",
            new { count = organizations.Count },
            traceId: httpContext.HttpContext?.TraceIdentifier,
            ipAddress: httpContext.HttpContext?.Connection.RemoteIpAddress?.ToString(),
            ct: ct);

        return organizations;
    }

    public async Task<PlatformAccountResponse> UpdateAccountStatusAsync(
        Guid callerId, Guid targetUserId, AccountStatus status, CancellationToken ct = default)
    {
        await EnsurePlatformAdminAsync(callerId, ct);

        if (callerId == targetUserId)
            throw new PlatformAdminException(
                "SELF_STATUS_CHANGE_FORBIDDEN",
                "Platform administrators cannot change their own account status.",
                400);

        if (status == AccountStatus.PendingVerification)
            throw new PlatformAdminException(
                "INVALID_ACCOUNT_STATUS",
                "Pending verification is derived from the verification flow and cannot be set administratively.",
                400);

        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == targetUserId, ct)
            ?? throw new PlatformAdminException(
                "ACCOUNT_NOT_FOUND", "Account not found.", 404);

        var previous = user.Status;
        var now = DateTimeOffset.UtcNow;

        user.Status = status;

        var domain = await db.DomainUsers.SingleOrDefaultAsync(u => u.Id == targetUserId, ct);
        if (domain is not null)
        {
            domain.Status = status;
            domain.UpdatedAt = now;
        }

        // Suspended/deactivated accounts lose every session immediately. Access tokens are
        // also rejected by live session validation, so this is defense in depth.
        if (status is AccountStatus.Suspended or AccountStatus.Deactivated)
        {
            await db.RefreshTokens
                .Where(r => r.UserId == targetUserId && r.RevokedAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(r => r.RevokedAt, now)
                    .SetProperty(r => r.UpdatedAt, now), ct);
        }

        await db.SaveChangesAsync(ct);

        await audit.RecordAsync(
            callerId,
            companyId: null,
            targetResourceId: targetUserId,
            action: status == AccountStatus.Active
                ? "ACCOUNT_REACTIVATED"
                : status == AccountStatus.Suspended
                    ? "ACCOUNT_SUSPENDED"
                    : "ACCOUNT_DEACTIVATED",
            targetType: "User",
            metadata: new
            {
                previousStatus = previous.ToString(),
                newStatus = status.ToString(),
                sessionsRevoked = status is AccountStatus.Suspended or AccountStatus.Deactivated,
            },
            traceId: httpContext.HttpContext?.TraceIdentifier,
            ipAddress: httpContext.HttpContext?.Connection.RemoteIpAddress?.ToString(),
            ct: ct);

        return new PlatformAccountResponse(
            user.Id,
            user.Email ?? string.Empty,
            user.DisplayName,
            user.Status,
            user.IsPlatformAdmin,
            user.LastLoginAt);
    }

    private async Task EnsurePlatformAdminAsync(Guid callerId, CancellationToken ct)
    {
        var isAdmin = await db.Users
            .AsNoTracking()
            .AnyAsync(u => u.Id == callerId
                           && u.IsPlatformAdmin
                           && u.Status == AccountStatus.Active, ct);

        if (!isAdmin)
            throw new PlatformAdminException(
                "FORBIDDEN", "Platform administrator authorization is required.", 403);
    }
}
