using Urbanova.Domain.Common;

namespace Urbanova.Domain.Entities;

/// <summary>
/// Links a User to an Organization (Company) with an assigned OrganizationRole (Owner, Admin, Member).
/// </summary>
public sealed class OrganizationMembership : EntityBase
{
    public Guid CompanyId { get; set; }
    public Company? Company { get; set; }

    public Guid UserId { get; set; }
    public User? User { get; set; }

    public OrganizationRole Role { get; set; } = OrganizationRole.Member;

    /// <summary>
    /// Invited memberships have no access; only Active memberships grant organization
    /// and project access. Removal preserves the row as Revoked for audit/history.
    /// </summary>
    public MembershipStatus Status { get; set; } = MembershipStatus.Active;

    public DateTimeOffset? InvitedAt { get; set; }

    public DateTimeOffset? JoinedAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }
}
