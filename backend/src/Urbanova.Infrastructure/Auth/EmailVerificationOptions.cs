namespace Urbanova.Infrastructure.Auth;

/// <summary>Binds to the "EmailVerification" configuration section.</summary>
public sealed class EmailVerificationOptions
{
    public const string SectionName = "EmailVerification";

    /// <summary>Single-use link token lifetime in hours (default 24).</summary>
    public int TokenLifetimeHours { get; set; } = 24;

    /// <summary>
    /// Link template embedded in the verification email; <c>{token}</c> is substituted with
    /// the raw single-use token. PLACEHOLDER default until the frontend verification route
    /// exists — the backend contract is POST /api/auth/verify-email with the token in the body.
    /// </summary>
    public string UrlTemplate { get; set; } = "http://localhost:5173/verify-email?token={token}";

    /// <summary>
    /// Dedicated HMAC-SHA256 pepper for the 6-digit OTP. Supplied via user-secrets or the
    /// EmailVerification__OtpHashKey environment variable; it has no usable production default
    /// and must be at least 32 bytes of UTF-8 key material. Development gets an ephemeral
    /// fallback at startup (same convention as Jwt:Key); non-Development fails fast when
    /// missing or too weak.
    /// </summary>
    public string OtpHashKey { get; set; } = string.Empty;

    /// <summary>OTP lifetime in minutes (approved PR2 contract: 10).</summary>
    public int OtpLifetimeMinutes { get; set; } = 10;

    /// <summary>Wrong attempts allowed per issued OTP before it is invalidated (approved: 5).</summary>
    public int OtpMaxAttempts { get; set; } = 5;

    /// <summary>Minimum seconds between OTP issuances for the same account (approved: 60).</summary>
    public int OtpResendCooldownSeconds { get; set; } = 60;

    /// <summary>Maximum OTP issuances per rolling hour per account (approved: 5).</summary>
    public int OtpMaxIssuancesPerHour { get; set; } = 5;
}
