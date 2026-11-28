namespace Urbanova.Application.Auth;

/// <summary>
/// Verified identity extracted from a cryptographically validated Google ID token.
/// <para>
/// Only these four claims cross the trust boundary. Google claims can NEVER grant tenant,
/// organization, role, company, membership, hosted-domain or platform-admin authorization:
/// authorization is derived exclusively from Urbanova's own persisted state. The raw Google ID
/// token is never returned here, logged or persisted. <see cref="EmailVerified"/> is always
/// <c>true</c> for a token that passed verification (unverified-email tokens are rejected).
/// </para>
/// </summary>
public sealed record GoogleVerifiedIdentity(
    string Subject,
    string Email,
    bool EmailVerified,
    string? FullName);

/// <summary>
/// Verifies Google ID tokens cryptographically (RS256, Google JWKS, issuer, audience,
/// expiry, not-before, issued-at and maximum token age) and returns verified identity claims.
/// Implementations MUST NOT echo the raw token in exceptions, logs or results, and MUST NOT
/// surface third-party exception content capable of echoing token material. When Google
/// Sign-In is not safely configured, implementations throw <see cref="AuthException"/> with
/// <c>GOOGLE_AUTH_NOT_CONFIGURED</c> (fail closed / safe-disabled).
/// </summary>
public interface IGoogleTokenVerifier
{
    Task<GoogleVerifiedIdentity> VerifyAsync(string idToken, CancellationToken ct = default);
}
