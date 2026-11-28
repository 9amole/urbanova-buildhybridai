using Microsoft.AspNetCore.Identity;
using Urbanova.Domain;

namespace Urbanova.Infrastructure.Persistence;

/// <summary>
/// ASP.NET Identity user (auth credentials). Domain.Entities.User mirrors
/// Id/Email/DisplayName for ownership display; ids are shared Guids (synced Phase 3).
/// </summary>
public sealed class UrbanovaIdentityUser : IdentityUser<Guid>
{
    public string? DisplayName { get; set; }

    /// <summary>
    /// VULN-004: set by register-with-company, cleared atomically when the emailed single-use
    /// token is redeemed. While set, sign-in and refresh answer exactly like invalid
    /// credentials. Accounts created any other way keep the default (false) and are
    /// unaffected — legacy registration and existing users retain their behavior.
    /// </summary>
    public bool RequiresEmailVerification { get; set; }

    public AccountStatus Status { get; set; } = AccountStatus.Active;

    public DateTimeOffset? EmailVerifiedAt { get; set; }

    public DateTimeOffset? LastLoginAt { get; set; }

    /// <summary>
    /// Internal operational role. Enforced only through explicitly authorized
    /// platform-administration endpoints; it never implies project content access.
    /// </summary>
    public bool IsPlatformAdmin { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
