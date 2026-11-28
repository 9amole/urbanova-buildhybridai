using Urbanova.Domain.Common;

namespace Urbanova.Domain.Entities;

/// <summary>
/// Persisted email-verification token (VULN-004). Only the SHA-256 hash of the plaintext
/// token is stored — the plaintext exists once in the delivered email and is never
/// persisted or logged (same storage discipline as <see cref="RefreshToken"/>).
/// Single-use: redemption stamps <see cref="ConsumedAt"/> atomically, and replaying a
/// consumed or expired token fails with the same generic error as an unknown one.
/// </summary>
public sealed class EmailVerificationToken : EntityBase
{
    public Guid UserId { get; set; }

    /// <summary>SHA-256 hex of the plaintext token. Unique.</summary>
    public string TokenHash { get; set; } = string.Empty;

    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>Set exactly once, atomically, when the token is successfully redeemed.</summary>
    public DateTimeOffset? ConsumedAt { get; set; }

    public bool IsActive(DateTimeOffset now) => ConsumedAt is null && now < ExpiresAt;
}
