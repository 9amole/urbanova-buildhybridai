namespace Urbanova.Application.Auth;

/// <summary>JWT + refresh-token primitives. Implementation is infrastructure (needs signing key).</summary>
public interface ITokenService
{
    /// <summary>
    /// Issues a signed access token + its UTC expiry for the given user. The token is bound
    /// to <paramref name="sessionId"/>, the persisted refresh-token row that represents the
    /// authenticated session; logout or revocation of that row invalidates the access token.
    /// The platform-admin flag is a separate operational authorization claim and never grants
    /// customer organization or project access by itself.
    /// </summary>
    (string Token, DateTimeOffset ExpiresAtUtc) CreateAccessToken(
        Guid userId,
        string email,
        Guid sessionId,
        bool isPlatformAdmin);

    /// <summary>Generates a plaintext refresh token with its SHA-256 hash (hash is what gets stored).</summary>
    (string Token, string TokenHash) CreateRefreshToken();

    /// <summary>SHA-256 hex of a presented refresh token for hash comparison.</summary>
    string HashRefreshToken(string token);

    /// <summary>
    /// Generates a URL-safe plaintext email-verification token (VULN-004) with its SHA-256
    /// hash — only the hash is stored; the plaintext exists once in the delivered email.
    /// </summary>
    (string Token, string TokenHash) CreateEmailVerificationToken();

    /// <summary>SHA-256 hex of a presented email-verification token for hash comparison.</summary>
    string HashEmailVerificationToken(string token);

    /// <summary>
    /// Generates a 256-bit opaque Base64Url password-reset token with its SHA-256 hash. Only the
    /// hash is persisted; the plaintext exists once in the delivered reset email.
    /// </summary>
    (string Token, string TokenHash) CreatePasswordResetToken();

    /// <summary>SHA-256 hex of a presented password-reset token for hash comparison.</summary>
    string HashPasswordResetToken(string token);
}
