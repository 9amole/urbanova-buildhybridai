using Urbanova.Domain.Common;

namespace Urbanova.Domain.Entities;

/// <summary>
/// Two-step organization ownership transfer. The current Owner initiates; the
/// proposed new Owner must explicitly accept before any role changes are committed.
/// An organization therefore always keeps a valid Owner.
/// </summary>
public sealed class OwnershipTransfer : EntityBase
{
    public Guid CompanyId { get; set; }
    public Company? Company { get; set; }

    public Guid FromOwnerId { get; set; }

    public Guid ToOwnerId { get; set; }

    public OwnershipTransferStatus Status { get; set; } = OwnershipTransferStatus.Pending;

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public DateTimeOffset? CancelledAt { get; set; }
}
