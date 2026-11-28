using Urbanova.Domain.Common;

namespace Urbanova.Domain.Entities;

/// <summary>
/// Short-lived email OTP challenge (6-digit code, 10-minute default lifetime) that coexists
/// with the legacy single-use link token. Only the HMAC-SHA256 hash of the code is stored —
/// the raw code exists once in the delivered email and is never persisted or logged.
/// <para>
/// One active challenge per user is enforced by a filtered unique index on
/// <see cref="UserId"/> where <see cref="ConsumedAt"/> and <see cref="InvalidatedAt"/> are
/// null; issuance always invalidates the previous active row in the same transaction.
/// </para>
/// </summary>
public sealed class EmailOtpChallenge : EntityBase
{
    public Guid UserId { get; set; }

    /// <summary>HMAC-SHA256 hex of the raw 6-digit code (never the raw code).</summary>
    public string CodeHash { get; set; } = string.Empty;

    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>Wrong verification attempts so far. Starts at 0; the fifth wrong attempt invalidates.</summary>
    public int AttemptCount { get; set; }

    /// <summary>Set exactly once, atomically, when the code is successfully verified.</summary>
    public DateTimeOffset? ConsumedAt { get; set; }

    /// <summary>Set when the challenge is superseded by a resend, the attempt limit, or link verification.</summary>
    public DateTimeOffset? InvalidatedAt { get; set; }

    public bool IsActive(DateTimeOffset now) =>
        ConsumedAt is null && InvalidatedAt is null && now < ExpiresAt;
}
