using Urbanova.Domain;

namespace Urbanova.Application.Organizations;

public interface IOrganizationService
{
    Task<OrganizationResponse> CreateOrganizationAsync(
        Guid callerId, CreateOrganizationRequest request, CancellationToken ct = default);

    Task<OrganizationResponse> GetOrganizationAsync(
        Guid companyId, Guid callerId, CancellationToken ct = default);

    Task<OrganizationResponse> UpdateSubscriptionPlanAsync(
        Guid companyId, Guid callerId, UpdateOrganizationPlanRequest request, CancellationToken ct = default);

    Task<IReadOnlyList<OrganizationMemberResponse>> ListMembersAsync(Guid companyId, Guid callerId, CancellationToken ct = default);

    Task<OrganizationInvitationResponse> InviteMemberAsync(Guid companyId, Guid callerId, CreateInvitationRequest request, CancellationToken ct = default);

    Task<IReadOnlyList<OrganizationInvitationResponse>> ListInvitationsAsync(Guid companyId, Guid callerId, CancellationToken ct = default);

    Task CancelInvitationAsync(Guid companyId, Guid callerId, Guid invitationId, CancellationToken ct = default);

    Task ResendInvitationAsync(Guid companyId, Guid callerId, Guid invitationId, CancellationToken ct = default);

    Task<OrganizationMemberResponse> AcceptInvitationAsync(string rawToken, Guid callerId, string callerEmail, CancellationToken ct = default);

    Task<OrganizationMemberResponse> UpdateMemberRoleAsync(Guid companyId, Guid callerId, Guid targetUserId, OrganizationRole newRole, CancellationToken ct = default);

    Task RemoveMemberAsync(Guid companyId, Guid callerId, Guid targetUserId, CancellationToken ct = default);

    /// <summary>
    /// Step 1 of a two-step ownership transfer: the current Owner proposes an active
    /// member. No role changes until the proposed member explicitly accepts.
    /// </summary>
    Task<OwnershipTransferResponse> TransferOwnershipAsync(Guid companyId, Guid callerId, Guid newOwnerId, CancellationToken ct = default);

    /// <summary>Step 2: the proposed member explicitly accepts the pending transfer.</summary>
    Task<OwnershipTransferResponse> AcceptOwnershipTransferAsync(Guid companyId, Guid callerId, Guid transferId, CancellationToken ct = default);

    Task<OwnershipTransferResponse?> GetPendingOwnershipTransferAsync(Guid companyId, Guid callerId, CancellationToken ct = default);

    Task CancelOwnershipTransferAsync(Guid companyId, Guid callerId, Guid transferId, CancellationToken ct = default);

    Task<IReadOnlyList<ProjectMemberResponse>> ListProjectMembersAsync(Guid projectId, Guid callerId, CancellationToken ct = default);

    Task<ProjectMemberResponse> AssignProjectMemberAsync(Guid projectId, Guid callerId, AssignProjectMemberRequest request, CancellationToken ct = default);

    Task RemoveProjectMemberAsync(Guid projectId, Guid callerId, Guid targetUserId, CancellationToken ct = default);

    /// <summary>
    /// Active organization role for the caller, or null when the caller is not an
    /// active member. Used by the legacy company-directory controller to prevent
    /// cross-organization edits of organization-owned companies.
    /// </summary>
    Task<OrganizationRole?> GetCallerRoleAsync(Guid companyId, Guid callerId, CancellationToken ct = default);

    /// <summary>True when the company is a Module 1 organization (it has an Owner).</summary>
    Task<bool> IsOrganizationOwnedAsync(Guid companyId, CancellationToken ct = default);
}
