using Urbanova.Domain;

namespace Urbanova.Application.Organizations;

public sealed record OrganizationMemberResponse(
    Guid UserId,
    string Email,
    string? DisplayName,
    OrganizationRole Role,
    DateTimeOffset JoinedAt,
    MembershipStatus Status = MembershipStatus.Active);

public sealed record OrganizationInvitationResponse(
    Guid Id,
    Guid CompanyId,
    string InviteeEmail,
    OrganizationRole Role,
    InvitationStatus Status,
    DateTimeOffset ExpiresAt,
    DateTimeOffset CreatedAt);

public sealed record CreateInvitationRequest(
    string Email,
    OrganizationRole Role);

/// <summary>
/// The invitation secret is supplied only in the request body.  Keeping it out of
/// routes and query strings prevents it appearing in server access logs, proxies,
/// referrers, and diagnostics.
/// </summary>
public sealed record AcceptInvitationRequest(string Token);

public sealed record UpdateMemberRoleRequest(
    OrganizationRole Role);

public sealed record TransferOwnershipRequest(
    Guid NewOwnerId);

public sealed record OwnershipTransferResponse(
    Guid Id,
    Guid CompanyId,
    Guid FromOwnerId,
    Guid ToOwnerId,
    OwnershipTransferStatus Status,
    DateTimeOffset ExpiresAt,
    DateTimeOffset CreatedAt);

public sealed record CreateOrganizationRequest(
    string Name,
    SubscriptionPlan SubscriptionPlan = SubscriptionPlan.Business);

public sealed record UpdateOrganizationPlanRequest(
    SubscriptionPlan SubscriptionPlan);

public sealed record OrganizationResponse(
    Guid Id,
    string Name,
    OrganizationStatus Status,
    SubscriptionPlan SubscriptionPlan,
    OrganizationRole? CallerRole);

public sealed record ProjectMemberResponse(
    Guid UserId,
    string Email,
    string? DisplayName,
    ProjectRole Role,
    DateTimeOffset AssignedAt);

public sealed record AssignProjectMemberRequest(
    Guid UserId,
    ProjectRole Role);

public sealed record AuditLogResponse(
    Guid Id,
    Guid? ActorId,
    Guid? CompanyId,
    Guid? TargetResourceId,
    string Action,
    string TargetType,
    string Outcome,
    string? MetadataJson,
    DateTimeOffset CreatedAt);
