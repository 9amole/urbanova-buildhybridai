using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Urbanova.Application.Organizations;
using Urbanova.Domain;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.Infrastructure.Organizations;

public sealed class AuditLogService(AppDbContext db) : IAuditLogService
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    public async Task RecordAsync(
        Guid? actorId,
        Guid? companyId,
        Guid? targetResourceId,
        string action,
        string targetType,
        object? metadata = null,
        string? traceId = null,
        string? ipAddress = null,
        CancellationToken ct = default,
        string outcome = "Success")
    {
        string? metaJson = null;
        if (metadata is not null)
        {
            try
            {
                metaJson = JsonSerializer.Serialize(metadata, JsonOpts);
            }
            catch
            {
                // Never fail business operations due to metadata serialization failure
            }
        }

        var log = new AuditLog
        {
            ActorId = actorId,
            CompanyId = companyId,
            TargetResourceId = targetResourceId,
            Action = action,
            TargetType = targetType,
            Outcome = outcome,
            MetadataJson = metaJson,
            TraceId = traceId,
            IpAddress = ipAddress,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        db.AuditLogs.Add(log);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<AuditLogResponse>> ListAsync(
        Guid companyId,
        Guid callerId,
        int limit = 50,
        CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, 200);

        // Audit trails contain member emails and security events: only organization
        // Owners/Admins may read them. Callers outside the organization get 403, never
        // an empty list that could confirm which company ids exist.
        var callerActive = await db.Users.AnyAsync(u => u.Id == callerId
            && u.Status != AccountStatus.Suspended
            && u.Status != AccountStatus.Deactivated, ct);

        var isPrivileged = callerActive
            && (await db.Companies.AnyAsync(c => c.Id == companyId
                    && c.OwnerId == callerId
                    && c.Status == OrganizationStatus.Active, ct)
                || await db.OrganizationMemberships.AnyAsync(m =>
                    m.CompanyId == companyId
                    && m.UserId == callerId
                    && m.Status == MembershipStatus.Active
                    && (m.Role == OrganizationRole.Owner
                        || m.Role == OrganizationRole.Admin), ct));

        if (!isPrivileged)
            throw new OrganizationException(
                "FORBIDDEN", "Only organization Owners and Admins can view the audit log.", 403);

        return await db.AuditLogs
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId)
            .OrderByDescending(a => a.CreatedAt)
            .Take(limit)
            .Select(a => new AuditLogResponse(
                a.Id,
                a.ActorId,
                a.CompanyId,
                a.TargetResourceId,
                a.Action,
                a.TargetType,
                a.Outcome,
                a.MetadataJson,
                a.CreatedAt))
            .ToListAsync(ct);
    }
}
