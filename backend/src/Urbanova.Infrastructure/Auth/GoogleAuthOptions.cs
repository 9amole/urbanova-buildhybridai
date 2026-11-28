namespace Urbanova.Infrastructure.Auth;

/// <summary>
/// Dedicated configuration for Google Sign-In ID token verification (<c>GoogleAuth</c> section).
/// <para>
/// Safe-disabled: an empty <see cref="ClientIds"/> means the feature is off; every Google login
/// then fails closed. There is NO Google client secret (Google Identity Services ID tokens are
/// verified asymmetrically against Google's public JWKS) and NO fallback to <c>Jwt:Key</c>,
/// <c>AiEngine:BridgeKey</c> or <c>AiEngineService:ServiceKey</c>. No real client ID is committed;
/// supply IDs via user-secrets / environment (<c>GoogleAuth__ClientIds__0</c>) / appsettings.Local.
/// </para>
/// </summary>
public sealed class GoogleAuthOptions
{
    public const string SectionName = "GoogleAuth";

    /// <summary>Official Google JWKS host. Production must use it unless a test-only override is used.</summary>
    public const string OfficialGoogleJwksHost = "www.googleapis.com";

    public const string DefaultJwksUri = "https://www.googleapis.com/oauth2/v3/certs";

    /// <summary>
    /// Evidence-backed safe maximum acceptable Google ID-token age in minutes. Google issues
    /// ID tokens with a one-hour (3600 s) lifetime and its own verification guidance caps
    /// acceptance at that lifetime; we pick 60 minutes aligned to Google's documented expiry
    /// plus a separate bounded 2-minute clock skew, and reject any token whose <c>iat</c> is
    /// older than this regardless of <c>exp</c>. See backend/docs/GOOGLE_SIGN_IN.md.
    /// </summary>
    public const int DefaultMaxTokenAgeMinutes = 60;

    /// <summary>Hard maximum clock skew (minutes). Google allows ~1-5 min; requirement caps at 2.</summary>
    public const int MaxClockSkewMinutes = 2;

    /// <summary>
    /// Allowed Google OAuth 2.0 Web Client IDs (array; one entry per audience). Empty = safe-disabled.
    /// Trimmed and de-duplicated for matching. Public identifiers, not secrets.
    /// </summary>
    public string[] ClientIds { get; set; } = [];

    /// <summary>Google JWKS endpoint. Must be an absolute HTTPS URI. Default is the official Google JWKS host.</summary>
    public string JwksUri { get; set; } = DefaultJwksUri;

    /// <summary>Maximum acceptable age of a Google ID token (minutes) measured from <c>iat</c>. Must be positive.</summary>
    public int MaxTokenAgeMinutes { get; set; } = DefaultMaxTokenAgeMinutes;

    /// <summary>True when at least one non-blank client ID is configured (feature enabled).</summary>
    public bool IsConfigured => ClientIds.Any(id => !string.IsNullOrWhiteSpace(id));

    /// <summary>Trimmed, de-duplicated, non-blank client IDs used for audience matching.</summary>
    public string[] GetNormalizedClientIds() =>
        ClientIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
}
