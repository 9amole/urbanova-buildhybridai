using Urbanova.Domain.Common;

namespace Urbanova.Domain.Entities;

/// <summary>
/// Domain profile for the authenticated user. Auth credentials live in
/// Infrastructure.UrbanovaIdentityUser (ASP.NET Identity); this row mirrors
/// Id + Email + DisplayName for ownership/audit display. Synced on register (Phase 3).
/// Id MUST equal the Identity user id (shared Guid).
/// </summary>
public sealed class User : EntityBase
{
    public string Email { get; set; } = string.Empty;

    public string? DisplayName { get; set; }

    /// <summary>
    /// Profile role captured at registration ("Engineer", "Project Manager", …).
    /// Display value only — NOT an ASP.NET Identity role; authorization stays owner-only.
    /// Null for users registered before the multi-step flow.
    /// </summary>
    public string? Role { get; set; }

    /// <summary>
    /// Optional LinkedIn personal-profile URL captured at registration, stored in its
    /// canonical HTTPS form (<c>https://…/in/&lt;profile&gt;</c>). Display value only —
    /// profile ownership is never verified. Null when omitted.
    /// </summary>
    public string? LinkedInUrl { get; set; }

    /// <summary>Optional employer link. Null for users without a company.</summary>
    public Guid? CompanyId { get; set; }

    public Company? Company { get; set; }

    public AccountStatus Status { get; set; } = AccountStatus.Active;

    /// <summary>When the account email was verified. Null for legacy or unverified accounts.</summary>
    public DateTimeOffset? EmailVerifiedAt { get; set; }

    /// <summary>Last successful password sign-in, where available.</summary>
    public DateTimeOffset? LastLoginAt { get; set; }

    /// <summary>
    /// Internal operational role. It grants only explicitly authorized platform
    /// administration; it never grants organization or project content access.
    /// </summary>
    public bool IsPlatformAdmin { get; set; }

    public ICollection<OrganizationMembership> OrganizationMemberships { get; set; } = [];

    public ICollection<ProjectMembership> ProjectMemberships { get; set; } = [];
}
