using Urbanova.Domain.Common;

namespace Urbanova.Domain.Entities;

/// <summary>
/// Secure invitation to join an organization with a proposed role.
/// Raw token is delivered via email and never persisted; only TokenHash is stored.
/// </summary>
public sealed class OrganizationInvitation : EntityBase
{
    public Guid CompanyId { get; set; }
    public Company? Company { get; set; }

    public string InviteeEmail { get; set; } = string.Empty;

    public OrganizationRole Role { get; set; } = OrganizationRole.Member;

    /// <summary>
    /// Hex-encoded SHA-256 hash of the cryptographically random invitation token.
    /// Raw token is never stored in the database or logged.
    /// </summary>
    public string TokenHash { get; set; } = string.Empty;

    public InvitationStatus Status { get; set; } = InvitationStatus.Pending;

    public DateTimeOffset ExpiresAt { get; set; }

    public Guid InvitedById { get; set; }

    public DateTimeOffset? AcceptedAt { get; set; }

    public DateTimeOffset? CancelledAt { get; set; }
}
