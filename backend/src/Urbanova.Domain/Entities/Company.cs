using Urbanova.Domain.Common;

namespace Urbanova.Domain.Entities;

/// <summary>
/// Company directory (user organization). Users link optionally via
/// <see cref="User.CompanyId"/>; deleting a company unlinks members (SET NULL),
/// never deletes users.
/// </summary>
public sealed class Company : EntityBase
{
    public Guid? OwnerId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    /// <summary>Organization lifecycle status. Only Active organizations grant member access.</summary>
    public OrganizationStatus Status { get; set; } = OrganizationStatus.Active;

    /// <summary>
    /// Commercial plan reference. Kept deliberately separate from member roles:
    /// changing it never grants or removes Owner/Admin/Editor/Viewer authorization.
    /// </summary>
    public SubscriptionPlan SubscriptionPlan { get; set; } = SubscriptionPlan.Business;

    /// <summary>
    /// Company profile captured by multi-step registration. Nullable: legacy rows and
    /// companies created through the generic directory CRUD may carry no profile.
    /// Allowed values are validated at the Application layer (CompanyAttributeValues).
    /// </summary>
    public string? CompanyType { get; set; }

    public string? CompanySize { get; set; }

    public string? Industry { get; set; }

    public string? Country { get; set; }

    public string? City { get; set; }

    public string? Address { get; set; }

    public string? Website { get; set; }

    public ICollection<User> Users { get; set; } = [];

    public ICollection<OrganizationMembership> Memberships { get; set; } = [];

    public ICollection<OrganizationInvitation> Invitations { get; set; } = [];

    public ICollection<OwnershipTransfer> OwnershipTransfers { get; set; } = [];

    public ICollection<Project> Projects { get; set; } = [];
}
