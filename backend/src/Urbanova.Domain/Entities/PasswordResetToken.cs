using Urbanova.Domain.Common;

namespace Urbanova.Domain.Entities;

/// <summary>
/// Dedicated password-recovery token. Only the SHA-256 hash of the 32-byte opaque token is
/// stored — the plaintext exists once in the delivered email and is never persisted or logged.
/// A token is single-use (<see cref="ConsumedAt"/>) and can be superseded by a later issuance
/// (<see cref="InvalidatedAt"/>); the filtered unique index in the persistence configuration
/// guarantees at most one open token per account.
/// </summary>
public sealed class PasswordResetToken : EntityBase
{
    public Guid UserId { get; set; }

    /// <summary>Lowercase SHA-256 hex of the plaintext token. Unique.</summary>
    public string TokenHash { get; set; } = string.Empty;

    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>Set exactly once, atomically, when the token successfully resets the password.</summary>
    public DateTimeOffset? ConsumedAt { get; set; }

    /// <summary>Set when a newer issuance supersedes this token or it is otherwise retired.</summary>
    public DateTimeOffset? InvalidatedAt { get; set; }

    public bool IsActive(DateTimeOffset now) =>
        ConsumedAt is null && InvalidatedAt is null && now < ExpiresAt;
}
