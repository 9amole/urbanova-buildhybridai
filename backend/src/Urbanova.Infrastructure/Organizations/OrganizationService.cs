using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Urbanova.Application.Email;
using Urbanova.Application.Organizations;
using Urbanova.Domain;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Auth.Ownership;
using Urbanova.Infrastructure.Email;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.Infrastructure.Organizations;

/// <summary>
/// Organization lifecycle, membership, invitation, project-assignment and ownership
/// transfer use cases. Authorization always derives from the caller's active organization
/// membership (or the legacy Company.OwnerId backstop); platform administration never
/// appears here, so a Platform Admin has no implicit organization or project access.
/// </summary>
public sealed class OrganizationService(
    AppDbContext db,
    IEmailQueue emailQueue,
    IAuditLogService audit,
    IProjectAccessChecker accessChecker,
    IOptions<InvitationOptions> invitationOptions) : IOrganizationService
{
    private static readonly TimeSpan OwnershipTransferLifetime = TimeSpan.FromDays(7);

    private static string HashToken(string rawToken) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken))).ToLowerInvariant();

    public async Task<OrganizationResponse> CreateOrganizationAsync(
        Guid callerId, CreateOrganizationRequest request, CancellationToken ct = default)
    {
        await EnsureCallerActiveAsync(callerId, ct);

        var name = request.Name.Trim();
        if (string.IsNullOrWhiteSpace(name))
            throw new OrganizationException("ORGANIZATION_NAME_REQUIRED", "Organization name is required.", 400);

        var company = new Company
        {
            Name = name,
            OwnerId = callerId,
            CreatedBy = callerId,
            Status = OrganizationStatus.Active,
            SubscriptionPlan = request.SubscriptionPlan,
        };
        db.Companies.Add(company);
        db.OrganizationMemberships.Add(new OrganizationMembership
        {
            CompanyId = company.Id,
            UserId = callerId,
            Role = OrganizationRole.Owner,
            Status = MembershipStatus.Active,
            JoinedAt = DateTimeOffset.UtcNow,
            CreatedBy = callerId,
        });

        var user = await db.DomainUsers.FirstOrDefaultAsync(u => u.Id == callerId, ct);
        if (user is not null && user.CompanyId is null)
            user.CompanyId = company.Id;

        await db.SaveChangesAsync(ct);

        await audit.RecordAsync(
            callerId, company.Id, company.Id, "ORGANIZATION_CREATED", "Company",
            new { name = company.Name, subscriptionPlan = company.SubscriptionPlan.ToString() }, ct: ct);

        return new OrganizationResponse(
            company.Id, company.Name, company.Status, company.SubscriptionPlan, OrganizationRole.Owner);
    }

    public async Task<OrganizationResponse> GetOrganizationAsync(
        Guid companyId, Guid callerId, CancellationToken ct = default)
    {
        await EnsureCallerActiveAsync(callerId, ct);

        var company = await db.Companies.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == companyId, ct)
            ?? throw new OrganizationException("ORGANIZATION_NOT_FOUND", "Organization not found.", 404);

        var role = await GetCallerRoleAsync(companyId, callerId, ct);
        if (role is null)
            throw new OrganizationException("FORBIDDEN", "You are not a member of this organization.", 403);

        return new OrganizationResponse(
            company.Id, company.Name, company.Status, company.SubscriptionPlan, role);
    }

    public async Task<OrganizationResponse> UpdateSubscriptionPlanAsync(
        Guid companyId, Guid callerId, UpdateOrganizationPlanRequest request, CancellationToken ct = default)
    {
        var company = await LoadActiveCompanyAsync(companyId, ct);
        var callerRole = await GetCallerRoleAsync(companyId, callerId, ct);

        if (callerRole != OrganizationRole.Owner)
            throw new OrganizationException(
                "FORBIDDEN", "Only the organization Owner can change the subscription plan.", 403);

        var previous = company.SubscriptionPlan;
        company.SubscriptionPlan = request.SubscriptionPlan;
        await db.SaveChangesAsync(ct);

        // Plan changes are strictly commercial: member and project roles are untouched.
        await audit.RecordAsync(
            callerId, companyId, companyId, "ORGANIZATION_PLAN_CHANGED", "Company",
            new
            {
                previousPlan = previous.ToString(),
                newPlan = company.SubscriptionPlan.ToString(),
            }, ct: ct);

        var callerRoleAfter = await GetCallerRoleAsync(companyId, callerId, ct);
        return new OrganizationResponse(
            company.Id, company.Name, company.Status, company.SubscriptionPlan, callerRoleAfter);
    }

    public async Task<IReadOnlyList<OrganizationMemberResponse>> ListMembersAsync(
        Guid companyId, Guid callerId, CancellationToken ct = default)
    {
        await EnsureCallerActiveAsync(callerId, ct);

        var company = await db.Companies.Include(c => c.Memberships)
            .FirstOrDefaultAsync(c => c.Id == companyId, ct)
            ?? throw new OrganizationException("ORGANIZATION_NOT_FOUND", "Organization not found.", 404);

        if (company.Status != OrganizationStatus.Active)
            throw new OrganizationException(
                "ORGANIZATION_INACTIVE", "This organization is not active.", 403);

        // Repair organizations created before OwnerId/Owner membership existed. Only the
        // linked creator is eligible, so a stranger's GET can never claim the company.
        if (!company.OwnerId.HasValue && company.CreatedBy == callerId
            && await db.DomainUsers.AnyAsync(u => u.Id == callerId && u.CompanyId == companyId, ct))
        {
            company.OwnerId = callerId;
            if (!company.Memberships.Any(m => m.UserId == callerId))
            {
                company.Memberships.Add(new OrganizationMembership
                {
                    CompanyId = companyId,
                    UserId = callerId,
                    Role = OrganizationRole.Owner,
                    Status = MembershipStatus.Active,
                    JoinedAt = DateTimeOffset.UtcNow,
                    CreatedBy = callerId,
                });
            }
            await db.SaveChangesAsync(ct);
        }

        // Auto-seed owner membership if missing from initial multi-step registration.
        if (company.OwnerId.HasValue && !company.Memberships.Any(m => m.UserId == company.OwnerId.Value))
        {
            company.Memberships.Add(new OrganizationMembership
            {
                CompanyId = companyId,
                UserId = company.OwnerId.Value,
                Role = OrganizationRole.Owner,
                Status = MembershipStatus.Active,
                JoinedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(ct);
        }

        var isMember = await db.OrganizationMemberships.AnyAsync(m =>
                m.CompanyId == companyId
                && m.UserId == callerId
                && m.Status == MembershipStatus.Active, ct)
            || company.OwnerId == callerId;

        if (!isMember)
            throw new OrganizationException("FORBIDDEN", "You are not a member of this organization.", 403);

        var memberships = await db.OrganizationMemberships
            .AsNoTracking()
            .Include(m => m.User)
            .Where(m => m.CompanyId == companyId && m.Status == MembershipStatus.Active)
            .OrderBy(m => m.CreatedAt)
            .ToListAsync(ct);

        return memberships
            .Where(m => m.User is not null)
            .Select(m => new OrganizationMemberResponse(
                m.UserId,
                m.User!.Email,
                m.User.DisplayName,
                m.Role,
                m.JoinedAt ?? m.CreatedAt,
                m.Status))
            .ToList();
    }

    public async Task<OrganizationInvitationResponse> InviteMemberAsync(
        Guid companyId, Guid callerId, CreateInvitationRequest request, CancellationToken ct = default)
    {
        var company = await LoadActiveCompanyAsync(companyId, ct);

        var callerRole = await GetCallerRoleAsync(companyId, callerId, ct);
        if (callerRole is not (OrganizationRole.Owner or OrganizationRole.Admin))
            throw new OrganizationException("FORBIDDEN", "Only organization Owners and Admins can invite members.", 403);

        if (request.Role == OrganizationRole.Owner)
            throw new OrganizationException("CANNOT_INVITE_AS_OWNER", "Invitations cannot grant Owner role directly.", 400);

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();

        var alreadyMember = await db.OrganizationMemberships
            .Include(m => m.User)
            .AnyAsync(m => m.CompanyId == companyId
                && m.Status == MembershipStatus.Active
                && m.User != null
                && m.User.Email.ToLower() == normalizedEmail, ct);

        if (alreadyMember)
            throw new OrganizationException("ALREADY_MEMBER", "This user is already a member of the organization.", 409);

        // Cancel existing pending invitations for this email to avoid duplicate active links.
        var existingPending = await db.OrganizationInvitations
            .Where(i => i.CompanyId == companyId
                && i.InviteeEmail.ToLower() == normalizedEmail
                && i.Status == InvitationStatus.Pending)
            .ToListAsync(ct);

        foreach (var old in existingPending)
        {
            old.Status = InvitationStatus.Cancelled;
            old.CancelledAt = DateTimeOffset.UtcNow;
        }

        var now = DateTimeOffset.UtcNow;

        var rawToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var tokenHash = HashToken(rawToken);

        var invitation = new OrganizationInvitation
        {
            CompanyId = companyId,
            InviteeEmail = normalizedEmail,
            Role = request.Role,
            TokenHash = tokenHash,
            Status = InvitationStatus.Pending,
            ExpiresAt = now.AddDays(invitationOptions.Value.TokenLifetimeDays),
            InvitedById = callerId,
            CreatedAt = now,
        };

        db.OrganizationInvitations.Add(invitation);
        await db.SaveChangesAsync(ct);

        // Deliver invitation email asynchronously.
        var emailMessage = InvitationEmail.Compose(
            normalizedEmail,
            company.Name,
            request.Role,
            invitationOptions.Value.BuildAcceptUrl(rawToken),
            invitationOptions.Value.TokenLifetimeDays);
        await emailQueue.EnqueueAsync(emailMessage, ct);

        await audit.RecordAsync(
            callerId, companyId, invitation.Id, "INVITATION_CREATED", "OrganizationInvitation",
            new { email = normalizedEmail, role = request.Role.ToString() }, ct: ct);

        return new OrganizationInvitationResponse(
            invitation.Id,
            invitation.CompanyId,
            invitation.InviteeEmail,
            invitation.Role,
            invitation.Status,
            invitation.ExpiresAt,
            invitation.CreatedAt);
    }

    public async Task<IReadOnlyList<OrganizationInvitationResponse>> ListInvitationsAsync(
        Guid companyId, Guid callerId, CancellationToken ct = default)
    {
        await LoadActiveCompanyAsync(companyId, ct);

        var callerRole = await GetCallerRoleAsync(companyId, callerId, ct);
        if (callerRole is not (OrganizationRole.Owner or OrganizationRole.Admin))
            throw new OrganizationException("FORBIDDEN", "Only organization Owners and Admins can view invitations.", 403);

        var now = DateTimeOffset.UtcNow;
        return await db.OrganizationInvitations
            .AsNoTracking()
            .Where(i => i.CompanyId == companyId && i.Status == InvitationStatus.Pending && i.ExpiresAt > now)
            .OrderByDescending(i => i.CreatedAt)
            .Select(i => new OrganizationInvitationResponse(
                i.Id,
                i.CompanyId,
                i.InviteeEmail,
                i.Role,
                i.Status,
                i.ExpiresAt,
                i.CreatedAt))
            .ToListAsync(ct);
    }

    public async Task CancelInvitationAsync(
        Guid companyId, Guid callerId, Guid invitationId, CancellationToken ct = default)
    {
        await LoadActiveCompanyAsync(companyId, ct);

        var callerRole = await GetCallerRoleAsync(companyId, callerId, ct);
        if (callerRole is not (OrganizationRole.Owner or OrganizationRole.Admin))
            throw new OrganizationException("FORBIDDEN", "Only organization Owners and Admins can cancel invitations.", 403);

        var invitation = await db.OrganizationInvitations
            .FirstOrDefaultAsync(i => i.Id == invitationId && i.CompanyId == companyId, ct)
            ?? throw new OrganizationException("INVITATION_NOT_FOUND", "Invitation not found.", 404);

        if (invitation.Status == InvitationStatus.Pending)
        {
            invitation.Status = InvitationStatus.Cancelled;
            invitation.CancelledAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);

            await audit.RecordAsync(
                callerId, companyId, invitation.Id, "INVITATION_CANCELLED", "OrganizationInvitation",
                new { email = invitation.InviteeEmail }, ct: ct);
        }
    }

    public async Task ResendInvitationAsync(
        Guid companyId, Guid callerId, Guid invitationId, CancellationToken ct = default)
    {
        await LoadActiveCompanyAsync(companyId, ct);

        var callerRole = await GetCallerRoleAsync(companyId, callerId, ct);
        if (callerRole is not (OrganizationRole.Owner or OrganizationRole.Admin))
            throw new OrganizationException("FORBIDDEN", "Only organization Owners and Admins can resend invitations.", 403);

        var invitation = await db.OrganizationInvitations
            .Include(i => i.Company)
            .FirstOrDefaultAsync(i => i.Id == invitationId && i.CompanyId == companyId, ct)
            ?? throw new OrganizationException("INVITATION_NOT_FOUND", "Invitation not found.", 404);

        if (invitation.Status == InvitationStatus.Accepted)
            throw new OrganizationException(
                "INVITATION_ALREADY_ACCEPTED", "This invitation has already been accepted.", 409);
        if (invitation.Status == InvitationStatus.Cancelled)
            throw new OrganizationException(
                "INVITATION_CANCELLED", "This invitation was cancelled. Send a new invitation instead.", 409);

        var inviteeAlreadyMember = await db.OrganizationMemberships
            .Include(m => m.User)
            .AnyAsync(m => m.CompanyId == companyId
                && m.Status == MembershipStatus.Active
                && m.User != null
                && m.User.Email.ToLower() == invitation.InviteeEmail.ToLower(), ct);
        if (inviteeAlreadyMember)
            throw new OrganizationException(
                "ALREADY_MEMBER", "This user is already a member of the organization.", 409);

        var now = DateTimeOffset.UtcNow;

        var rawToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        invitation.TokenHash = HashToken(rawToken);
        invitation.ExpiresAt = now.AddDays(invitationOptions.Value.TokenLifetimeDays);
        invitation.Status = InvitationStatus.Pending;
        invitation.AcceptedAt = null;
        invitation.CancelledAt = null;

        await db.SaveChangesAsync(ct);

        var companyName = invitation.Company?.Name ?? "Urbanova Workspace";
        var emailMessage = InvitationEmail.Compose(
            invitation.InviteeEmail,
            companyName,
            invitation.Role,
            invitationOptions.Value.BuildAcceptUrl(rawToken),
            invitationOptions.Value.TokenLifetimeDays);
        await emailQueue.EnqueueAsync(emailMessage, ct);

        await audit.RecordAsync(
            callerId, companyId, invitation.Id, "INVITATION_RESENT", "OrganizationInvitation",
            new { email = invitation.InviteeEmail }, ct: ct);
    }

    public async Task<OrganizationMemberResponse> AcceptInvitationAsync(
        string rawToken, Guid callerId, string callerEmail, CancellationToken ct = default)
    {
        await EnsureCallerActiveAsync(callerId, ct);

        var tokenHash = HashToken(rawToken.Trim());
        var invitation = await db.OrganizationInvitations
            .Include(i => i.Company)
            .FirstOrDefaultAsync(i => i.TokenHash == tokenHash, ct)
            ?? throw new OrganizationException("INVITATION_NOT_FOUND", "Invalid invitation token.", 404);

        if (invitation.Company is null || invitation.Company.Status != OrganizationStatus.Active)
            throw new OrganizationException(
                "ORGANIZATION_INACTIVE", "This organization is not active.", 403);

        if (invitation.Status != InvitationStatus.Pending || invitation.ExpiresAt < DateTimeOffset.UtcNow)
        {
            if (invitation.Status == InvitationStatus.Pending)
            {
                invitation.Status = InvitationStatus.Expired;
                await db.SaveChangesAsync(ct);
                await audit.RecordAsync(
                    callerId, invitation.CompanyId, invitation.Id, "INVITATION_EXPIRED",
                    "OrganizationInvitation", new { email = invitation.InviteeEmail }, ct: ct,
                    outcome: "Expired");
            }
            throw new OrganizationException("INVITATION_EXPIRED", "This invitation has expired or is no longer valid.", 400);
        }

        var normalizedCaller = callerEmail.Trim().ToLowerInvariant();
        if (!string.Equals(invitation.InviteeEmail.Trim(), normalizedCaller, StringComparison.OrdinalIgnoreCase))
            throw new OrganizationException("INVITATION_EMAIL_MISMATCH", "This invitation was sent to a different email address.", 403);

        var user = await db.DomainUsers.FirstOrDefaultAsync(u => u.Id == callerId, ct)
            ?? throw new OrganizationException("USER_NOT_FOUND", "Authenticated user profile not found.", 404);

        var now = DateTimeOffset.UtcNow;
        var existingMembership = await db.OrganizationMemberships
            .FirstOrDefaultAsync(m => m.CompanyId == invitation.CompanyId && m.UserId == callerId, ct);

        if (existingMembership is null)
        {
            existingMembership = new OrganizationMembership
            {
                CompanyId = invitation.CompanyId,
                UserId = callerId,
                Role = invitation.Role,
                Status = MembershipStatus.Active,
                JoinedAt = now,
                CreatedAt = now,
            };
            db.OrganizationMemberships.Add(existingMembership);

            if (!user.CompanyId.HasValue)
                user.CompanyId = invitation.CompanyId;
        }
        else if (existingMembership.Status != MembershipStatus.Active)
        {
            existingMembership.Role = invitation.Role;
            existingMembership.Status = MembershipStatus.Active;
            existingMembership.JoinedAt = now;
            existingMembership.RevokedAt = null;
            if (!user.CompanyId.HasValue)
                user.CompanyId = invitation.CompanyId;
        }

        invitation.Status = InvitationStatus.Accepted;
        invitation.AcceptedAt = now;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is DbUpdateException or DbUpdateConcurrencyException)
        {
            // Concurrent accept: another request created the same membership (unique index)
            // and accepted the invitation first. Treat that as an idempotent success.
            db.ChangeTracker.Clear();
            var membership = await db.OrganizationMemberships
                .AsNoTracking()
                .FirstOrDefaultAsync(m => m.CompanyId == invitation.CompanyId
                    && m.UserId == callerId
                    && m.Status == MembershipStatus.Active, ct);
            var accepted = await db.OrganizationInvitations
                .AsNoTracking()
                .AnyAsync(i => i.Id == invitation.Id && i.Status == InvitationStatus.Accepted, ct);

            if (membership is not null && accepted)
                return new OrganizationMemberResponse(
                    callerId, user.Email, user.DisplayName, membership.Role,
                    membership.JoinedAt ?? membership.CreatedAt, membership.Status);

            throw;
        }

        await audit.RecordAsync(
            callerId, invitation.CompanyId, existingMembership.Id, "INVITATION_ACCEPTED", "OrganizationMembership",
            new { email = normalizedCaller, role = existingMembership.Role.ToString() }, ct: ct);

        return new OrganizationMemberResponse(
            callerId,
            user.Email,
            user.DisplayName,
            existingMembership.Role,
            existingMembership.JoinedAt ?? existingMembership.CreatedAt,
            existingMembership.Status);
    }

    public async Task<OrganizationMemberResponse> UpdateMemberRoleAsync(
        Guid companyId, Guid callerId, Guid targetUserId, OrganizationRole newRole, CancellationToken ct = default)
    {
        await LoadActiveCompanyAsync(companyId, ct);

        var callerRole = await GetCallerRoleAsync(companyId, callerId, ct);
        if (callerRole is not (OrganizationRole.Owner or OrganizationRole.Admin))
            throw new OrganizationException("FORBIDDEN", "Only organization Owners and Admins can update roles.", 403);

        if (newRole == OrganizationRole.Owner)
            throw new OrganizationException("CANNOT_PROMOTE_TO_OWNER", "Cannot promote to Owner directly. Use ownership transfer.", 400);

        var targetMembership = await db.OrganizationMemberships
            .Include(m => m.User)
            .FirstOrDefaultAsync(m => m.CompanyId == companyId
                && m.UserId == targetUserId
                && m.Status == MembershipStatus.Active, ct)
            ?? throw new OrganizationException("MEMBER_NOT_FOUND", "Member not found in organization.", 404);

        if (targetMembership.Role == OrganizationRole.Owner)
            throw new OrganizationException("CANNOT_DEMOTE_OWNER", "Cannot change the role of the organization Owner.", 400);

        if (callerRole == OrganizationRole.Admin && targetMembership.Role == OrganizationRole.Admin && callerId != targetUserId)
            throw new OrganizationException("FORBIDDEN", "Admins cannot modify another Admin's role. Owner authorization required.", 403);

        var oldRole = targetMembership.Role;
        targetMembership.Role = newRole;
        await db.SaveChangesAsync(ct);

        await audit.RecordAsync(
            callerId, companyId, targetUserId, "MEMBER_ROLE_UPDATED", "OrganizationMembership",
            new { oldRole = oldRole.ToString(), newRole = newRole.ToString() }, ct: ct);

        return new OrganizationMemberResponse(
            targetUserId,
            targetMembership.User?.Email ?? string.Empty,
            targetMembership.User?.DisplayName,
            targetMembership.Role,
            targetMembership.JoinedAt ?? targetMembership.CreatedAt,
            targetMembership.Status);
    }

    public async Task RemoveMemberAsync(
        Guid companyId, Guid callerId, Guid targetUserId, CancellationToken ct = default)
    {
        await LoadActiveCompanyAsync(companyId, ct);

        var callerRole = await GetCallerRoleAsync(companyId, callerId, ct);
        var isSelfRemoval = callerId == targetUserId;

        if (!isSelfRemoval && callerRole is not (OrganizationRole.Owner or OrganizationRole.Admin))
            throw new OrganizationException("FORBIDDEN", "Only organization Owners and Admins can remove members.", 403);

        var targetMembership = await db.OrganizationMemberships
            .FirstOrDefaultAsync(m => m.CompanyId == companyId
                && m.UserId == targetUserId
                && m.Status == MembershipStatus.Active, ct)
            ?? throw new OrganizationException("MEMBER_NOT_FOUND", "Member not found in organization.", 404);

        if (targetMembership.Role == OrganizationRole.Owner)
            throw new OrganizationException("CANNOT_REMOVE_OWNER", "Cannot remove the organization Owner. Transfer ownership first.", 400);

        if (callerRole == OrganizationRole.Admin && targetMembership.Role == OrganizationRole.Admin && !isSelfRemoval)
            throw new OrganizationException("FORBIDDEN", "Admins cannot remove other Admins. Owner authorization required.", 403);

        var now = DateTimeOffset.UtcNow;

        // Revocation keeps the membership row for history and immediately removes explicit
        // project assignments in this organization. Unrelated organizations are untouched.
        targetMembership.Status = MembershipStatus.Revoked;
        targetMembership.RevokedAt = now;

        var projectMemberships = await db.ProjectMemberships
            .Include(pm => pm.Project)
            .Where(pm => pm.UserId == targetUserId && pm.Project != null && pm.Project.CompanyId == companyId)
            .ToListAsync(ct);

        if (projectMemberships.Count > 0)
            db.ProjectMemberships.RemoveRange(projectMemberships);

        var user = await db.DomainUsers.FirstOrDefaultAsync(u => u.Id == targetUserId, ct);
        if (user != null && user.CompanyId == companyId)
            user.CompanyId = null;

        await db.SaveChangesAsync(ct);

        await audit.RecordAsync(
            callerId, companyId, targetUserId, "MEMBER_REMOVED", "OrganizationMembership",
            new { status = MembershipStatus.Revoked.ToString(), revokedAt = now }, ct: ct);
    }

    public async Task<OwnershipTransferResponse> TransferOwnershipAsync(
        Guid companyId, Guid callerId, Guid newOwnerId, CancellationToken ct = default)
    {
        // EnableRetryOnFailure forbids user-initiated transactions outside an execution
        // strategy. The whole read-check-write unit is retried and stays atomic.
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();

            var company = await LoadActiveCompanyAsync(companyId, ct);

            var callerMembership = await db.OrganizationMemberships
                .FirstOrDefaultAsync(m => m.CompanyId == companyId
                    && m.UserId == callerId
                    && m.Status == MembershipStatus.Active, ct);

            var isCurrentOwner = company.OwnerId == callerId
                || callerMembership?.Role == OrganizationRole.Owner;

            if (!isCurrentOwner)
                throw new OrganizationException("FORBIDDEN", "Only the current Owner can transfer ownership.", 403);

            if (callerId == newOwnerId)
                throw new OrganizationException("INVALID_NEW_OWNER", "Cannot transfer ownership to yourself.", 400);

            var newOwnerMembership = await db.OrganizationMemberships
                .FirstOrDefaultAsync(m => m.CompanyId == companyId
                    && m.UserId == newOwnerId
                    && m.Status == MembershipStatus.Active, ct)
                ?? throw new OrganizationException(
                    "INVALID_NEW_OWNER", "Proposed new Owner must be an active member of this organization.", 400);

            await EnsureCallerActiveAsync(newOwnerId, ct);

            var now = DateTimeOffset.UtcNow;
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            try
            {
                // At most one pending transfer per organization: supersede any older proposal.
                var pending = await db.OwnershipTransfers
                    .Where(t => t.CompanyId == companyId && t.Status == OwnershipTransferStatus.Pending)
                    .ToListAsync(ct);
                foreach (var old in pending)
                {
                    old.Status = OwnershipTransferStatus.Cancelled;
                    old.CancelledAt = now;
                }

                var transfer = new OwnershipTransfer
                {
                    CompanyId = companyId,
                    FromOwnerId = callerId,
                    ToOwnerId = newOwnerId,
                    Status = OwnershipTransferStatus.Pending,
                    ExpiresAt = now.Add(OwnershipTransferLifetime),
                    CreatedBy = callerId,
                };
                db.OwnershipTransfers.Add(transfer);

                await db.SaveChangesAsync(ct);

                await audit.RecordAsync(
                    callerId, companyId, transfer.Id, "OWNERSHIP_TRANSFER_INITIATED", "OwnershipTransfer",
                    new { previousOwner = callerId, proposedOwner = newOwnerId }, ct: ct);

                await tx.CommitAsync(ct);

                return new OwnershipTransferResponse(
                    transfer.Id,
                    transfer.CompanyId,
                    transfer.FromOwnerId,
                    transfer.ToOwnerId,
                    transfer.Status,
                    transfer.ExpiresAt,
                    transfer.CreatedAt);
            }
            catch
            {
                await tx.RollbackAsync(ct);
                throw;
            }
        });
    }

    public async Task<OwnershipTransferResponse> AcceptOwnershipTransferAsync(
        Guid companyId, Guid callerId, Guid transferId, CancellationToken ct = default)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();

            var company = await LoadActiveCompanyAsync(companyId, ct);

            var transfer = await db.OwnershipTransfers
                .FirstOrDefaultAsync(t => t.Id == transferId && t.CompanyId == companyId, ct)
                ?? throw new OrganizationException("TRANSFER_NOT_FOUND", "Ownership transfer not found.", 404);

            if (transfer.ToOwnerId != callerId)
                throw new OrganizationException(
                    "FORBIDDEN", "Only the proposed new Owner can accept this transfer.", 403);

            if (transfer.Status == OwnershipTransferStatus.Accepted)
            {
                return new OwnershipTransferResponse(
                    transfer.Id, transfer.CompanyId, transfer.FromOwnerId, transfer.ToOwnerId,
                    transfer.Status, transfer.ExpiresAt, transfer.CreatedAt);
            }

            if (transfer.Status != OwnershipTransferStatus.Pending)
                throw new OrganizationException(
                    "TRANSFER_NOT_PENDING", "This ownership transfer is no longer pending.", 400);

            var now = DateTimeOffset.UtcNow;
            if (transfer.ExpiresAt <= now)
            {
                transfer.Status = OwnershipTransferStatus.Expired;
                await db.SaveChangesAsync(ct);
                await audit.RecordAsync(
                    callerId, companyId, transfer.Id, "OWNERSHIP_TRANSFER_EXPIRED", "OwnershipTransfer",
                    new { proposedOwner = transfer.ToOwnerId }, ct: ct, outcome: "Expired");
                throw new OrganizationException(
                    "TRANSFER_EXPIRED", "This ownership transfer has expired. Start a new transfer.", 400);
            }

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            try
            {
                if (company.OwnerId != transfer.FromOwnerId)
                    throw new OrganizationException(
                        "TRANSFER_STALE", "The organization Owner has changed. Start a new transfer.", 409);

                var fromMembership = await db.OrganizationMemberships
                    .FirstOrDefaultAsync(m => m.CompanyId == companyId
                        && m.UserId == transfer.FromOwnerId
                        && m.Status == MembershipStatus.Active, ct)
                    ?? throw new OrganizationException(
                        "TRANSFER_STALE", "The previous Owner is no longer an active member.", 409);

                var toMembership = await db.OrganizationMemberships
                    .FirstOrDefaultAsync(m => m.CompanyId == companyId
                        && m.UserId == transfer.ToOwnerId
                        && m.Status == MembershipStatus.Active, ct)
                    ?? throw new OrganizationException(
                        "TRANSFER_STALE", "The proposed Owner is no longer an active member.", 409);

                // Atomic role swap: the organization always has exactly one Owner.
                fromMembership.Role = OrganizationRole.Admin;
                toMembership.Role = OrganizationRole.Owner;
                company.OwnerId = transfer.ToOwnerId;
                transfer.Status = OwnershipTransferStatus.Accepted;
                transfer.CompletedAt = now;

                await db.SaveChangesAsync(ct);

                await audit.RecordAsync(
                    callerId, companyId, transfer.Id, "OWNERSHIP_TRANSFERRED", "Company",
                    new
                    {
                        previousOwner = transfer.FromOwnerId,
                        newOwner = transfer.ToOwnerId,
                        previousOwnerRole = OrganizationRole.Admin.ToString(),
                    }, ct: ct);

                await tx.CommitAsync(ct);

                return new OwnershipTransferResponse(
                    transfer.Id, transfer.CompanyId, transfer.FromOwnerId, transfer.ToOwnerId,
                    transfer.Status, transfer.ExpiresAt, transfer.CreatedAt);
            }
            catch (DbUpdateConcurrencyException)
            {
                await tx.RollbackAsync(ct);
                throw new OrganizationException(
                    "CONCURRENCY_CONFLICT",
                    "Ownership was changed by another request. Reload the organization and retry.",
                    409);
            }
            catch
            {
                await tx.RollbackAsync(ct);
                throw;
            }
        });
    }

    public async Task<OwnershipTransferResponse?> GetPendingOwnershipTransferAsync(
        Guid companyId, Guid callerId, CancellationToken ct = default)
    {
        await EnsureCallerActiveAsync(callerId, ct);

        var transfer = await db.OwnershipTransfers
            .AsNoTracking()
            .Where(t => t.CompanyId == companyId && t.Status == OwnershipTransferStatus.Pending)
            .OrderByDescending(t => t.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (transfer is null)
            return null;

        if (transfer.FromOwnerId != callerId && transfer.ToOwnerId != callerId)
            throw new OrganizationException(
                "FORBIDDEN", "Only the transfer participants can view this ownership transfer.", 403);

        if (transfer.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            await db.OwnershipTransfers
                .Where(t => t.Id == transfer.Id && t.Status == OwnershipTransferStatus.Pending)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.Status, OwnershipTransferStatus.Expired)
                    .SetProperty(t => t.UpdatedAt, DateTimeOffset.UtcNow), ct);
            return null;
        }

        return new OwnershipTransferResponse(
            transfer.Id, transfer.CompanyId, transfer.FromOwnerId, transfer.ToOwnerId,
            transfer.Status, transfer.ExpiresAt, transfer.CreatedAt);
    }

    public async Task CancelOwnershipTransferAsync(
        Guid companyId, Guid callerId, Guid transferId, CancellationToken ct = default)
    {
        await EnsureCallerActiveAsync(callerId, ct);

        var transfer = await db.OwnershipTransfers
            .FirstOrDefaultAsync(t => t.Id == transferId && t.CompanyId == companyId, ct)
            ?? throw new OrganizationException("TRANSFER_NOT_FOUND", "Ownership transfer not found.", 404);

        if (transfer.FromOwnerId != callerId && transfer.ToOwnerId != callerId)
            throw new OrganizationException(
                "FORBIDDEN", "Only the transfer participants can cancel this ownership transfer.", 403);

        if (transfer.Status != OwnershipTransferStatus.Pending)
            throw new OrganizationException(
                "TRANSFER_NOT_PENDING", "This ownership transfer is no longer pending.", 400);

        transfer.Status = OwnershipTransferStatus.Cancelled;
        transfer.CancelledAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        await audit.RecordAsync(
            callerId, companyId, transfer.Id, "OWNERSHIP_TRANSFER_CANCELLED", "OwnershipTransfer",
            new { proposedOwner = transfer.ToOwnerId }, ct: ct);
    }

    public async Task<IReadOnlyList<ProjectMemberResponse>> ListProjectMembersAsync(
        Guid projectId, Guid callerId, CancellationToken ct = default)
    {
        var canView = await accessChecker.CanViewAsync(callerId, projectId, ct);
        if (!canView)
            throw new OrganizationException("FORBIDDEN", "You do not have permission to view members for this project.", 403);

        return await db.ProjectMemberships
            .AsNoTracking()
            .Include(pm => pm.User)
            .Where(pm => pm.ProjectId == projectId)
            .Select(pm => new ProjectMemberResponse(
                pm.UserId,
                pm.User != null ? pm.User.Email : string.Empty,
                pm.User != null ? pm.User.DisplayName : null,
                pm.Role,
                pm.CreatedAt))
            .ToListAsync(ct);
    }

    public async Task<ProjectMemberResponse> AssignProjectMemberAsync(
        Guid projectId, Guid callerId, AssignProjectMemberRequest request, CancellationToken ct = default)
    {
        var canAdmin = await accessChecker.CanAdminAsync(callerId, projectId, ct);
        if (!canAdmin)
            throw new OrganizationException("FORBIDDEN", "Only project owners and organization admins can assign project members.", 403);

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId, ct)
            ?? throw new OrganizationException("PROJECT_NOT_FOUND", "Project not found.", 404);

        var targetUser = await db.DomainUsers.FirstOrDefaultAsync(u => u.Id == request.UserId, ct)
            ?? throw new OrganizationException("USER_NOT_FOUND", "User not found.", 404);

        if (!await IsCallerActiveAsync(request.UserId, ct))
            throw new OrganizationException(
                "USER_INACTIVE", "The selected user account is not active.", 400);

        // A project membership is only valid for an active member of the owning organization.
        if (project.CompanyId.HasValue)
        {
            await LoadActiveCompanyAsync(project.CompanyId.Value, ct);

            var isOrgMember = await db.OrganizationMemberships
                .AnyAsync(m => m.CompanyId == project.CompanyId.Value
                    && m.UserId == request.UserId
                    && m.Status == MembershipStatus.Active, ct);

            if (!isOrgMember)
                throw new OrganizationException(
                    "CROSS_ORGANIZATION_FORBIDDEN", "User must belong to the project's organization.", 400);
        }

        var membership = await db.ProjectMemberships
            .FirstOrDefaultAsync(pm => pm.ProjectId == projectId && pm.UserId == request.UserId, ct);

        if (membership is null)
        {
            membership = new ProjectMembership
            {
                ProjectId = projectId,
                UserId = request.UserId,
                Role = request.Role,
                CreatedAt = DateTimeOffset.UtcNow,
            };
            db.ProjectMemberships.Add(membership);
        }
        else
        {
            membership.Role = request.Role;
        }

        await db.SaveChangesAsync(ct);

        await audit.RecordAsync(
            callerId, project.CompanyId, projectId, "PROJECT_MEMBER_ASSIGNED", "ProjectMembership",
            new { targetUserId = request.UserId, role = request.Role.ToString() }, ct: ct);

        return new ProjectMemberResponse(
            targetUser.Id,
            targetUser.Email,
            targetUser.DisplayName,
            membership.Role,
            membership.CreatedAt);
    }

    public async Task RemoveProjectMemberAsync(
        Guid projectId, Guid callerId, Guid targetUserId, CancellationToken ct = default)
    {
        var canAdmin = await accessChecker.CanAdminAsync(callerId, projectId, ct);
        var isSelf = callerId == targetUserId;

        if (!canAdmin && !isSelf)
            throw new OrganizationException("FORBIDDEN", "Only project owners and organization admins can remove project members.", 403);

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId, ct)
            ?? throw new OrganizationException("PROJECT_NOT_FOUND", "Project not found.", 404);

        var membership = await db.ProjectMemberships
            .FirstOrDefaultAsync(pm => pm.ProjectId == projectId && pm.UserId == targetUserId, ct)
            ?? throw new OrganizationException("PROJECT_MEMBER_NOT_FOUND", "User is not assigned to this project.", 404);

        db.ProjectMemberships.Remove(membership);
        await db.SaveChangesAsync(ct);

        await audit.RecordAsync(
            callerId, project.CompanyId, projectId, "PROJECT_MEMBER_REMOVED", "ProjectMembership",
            new { targetUserId }, ct: ct);
    }

    public async Task<OrganizationRole?> GetCallerRoleAsync(
        Guid companyId, Guid callerId, CancellationToken ct = default)
    {
        if (!await IsCallerActiveAsync(callerId, ct))
            return null;

        await EnsureLegacyOwnerMembershipAsync(companyId, callerId, ct);

        var membership = await db.OrganizationMemberships
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.CompanyId == companyId
                && m.UserId == callerId
                && m.Status == MembershipStatus.Active, ct);

        if (membership != null)
            return membership.Role;

        var isOwner = await db.Companies.AnyAsync(c => c.Id == companyId && c.OwnerId == callerId, ct);
        return isOwner ? OrganizationRole.Owner : null;
    }

    public Task<bool> IsOrganizationOwnedAsync(Guid companyId, CancellationToken ct = default) =>
        db.Companies.AsNoTracking().AnyAsync(c => c.Id == companyId && c.OwnerId != null, ct);

    /// <summary>Suspended/deactivated accounts lose organization access immediately.</summary>
    private async Task<bool> IsCallerActiveAsync(Guid callerId, CancellationToken ct)
    {
        var status = await db.Users
            .Where(u => u.Id == callerId)
            .Select(u => (AccountStatus?)u.Status)
            .FirstOrDefaultAsync(ct);

        return status == AccountStatus.Active;
    }

    private async Task EnsureCallerActiveAsync(Guid callerId, CancellationToken ct)
    {
        if (!await IsCallerActiveAsync(callerId, ct))
            throw new OrganizationException("ACCOUNT_INACTIVE", "This account is not active.", 403);
    }

    private async Task<Company> LoadActiveCompanyAsync(Guid companyId, CancellationToken ct)
    {
        var company = await db.Companies
            .FirstOrDefaultAsync(c => c.Id == companyId, ct)
            ?? throw new OrganizationException("ORGANIZATION_NOT_FOUND", "Organization not found.", 404);

        if (company.Status != OrganizationStatus.Active)
            throw new OrganizationException(
                "ORGANIZATION_INACTIVE", "This organization is not active.", 403);

        return company;
    }

    /// <summary>
    /// Inviting or resending to an existing account creates a non-authorizing Invited
    /// membership so the data model records invitation state. Acceptance promotes it
    /// to Active with the invited role; revoked memberships can be re-invited safely.
    /// </summary>
    private async Task TrackInvitedMembershipAsync(
        Guid companyId, string normalizedEmail, OrganizationRole role, DateTimeOffset now,
        CancellationToken ct)
    {
        var invitee = await db.DomainUsers
            .FirstOrDefaultAsync(u => u.Email.ToLower() == normalizedEmail, ct);
        if (invitee is null)
            return;

        var membership = await db.OrganizationMemberships
            .FirstOrDefaultAsync(m => m.CompanyId == companyId && m.UserId == invitee.Id, ct);

        if (membership is null)
        {
            var entry = db.OrganizationMemberships.Add(new OrganizationMembership
            {
                CompanyId = companyId,
                UserId = invitee.Id,
                Role = role,
                Status = MembershipStatus.Invited,
                InvitedAt = now,
                CreatedAt = now,
            });
            entry.Property(m => m.Status).IsModified = true;
        }
        else if (membership.Status != MembershipStatus.Active)
        {
            membership.Role = role;
            membership.Status = MembershipStatus.Invited;
            membership.InvitedAt = now;
            membership.RevokedAt = null;
            db.Entry(membership).Property(m => m.Status).IsModified = true;
        }
    }

    /// <summary>
    /// Repairs companies created before <see cref="Company.OwnerId"/> and owner memberships
    /// existed. Only the linked creator is eligible; migration backfill normally covers
    /// existing rows, but a database that applied that migration earlier may still need this.
    /// </summary>
    private async Task EnsureLegacyOwnerMembershipAsync(
        Guid companyId, Guid callerId, CancellationToken ct)
    {
        var company = await db.Companies
            .Include(c => c.Memberships)
            .FirstOrDefaultAsync(c => c.Id == companyId, ct);

        if (company is null || company.OwnerId.HasValue || company.CreatedBy != callerId)
            return;

        var linkedCreator = await db.DomainUsers
            .AnyAsync(u => u.Id == callerId && u.CompanyId == companyId, ct);
        if (!linkedCreator)
            return;

        company.OwnerId = callerId;
        if (!company.Memberships.Any(m => m.UserId == callerId))
        {
            company.Memberships.Add(new OrganizationMembership
            {
                CompanyId = companyId,
                UserId = callerId,
                Role = OrganizationRole.Owner,
                Status = MembershipStatus.Active,
                JoinedAt = DateTimeOffset.UtcNow,
                CreatedBy = callerId,
            });
        }

        await db.SaveChangesAsync(ct);
    }
}



