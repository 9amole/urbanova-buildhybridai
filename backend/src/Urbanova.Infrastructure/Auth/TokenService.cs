using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Urbanova.Application.Auth;

namespace Urbanova.Infrastructure.Auth;

/// <summary>JWT issuance + opaque refresh-token generation/hashing.</summary>
public sealed class TokenService(IOptions<JwtOptions> options) : ITokenService
{
    private readonly JwtOptions _options = options.Value;

    public (string Token, DateTimeOffset ExpiresAtUtc) CreateAccessToken(
        Guid userId,
        string email,
        Guid sessionId,
        bool isPlatformAdmin)
    {
        var expires = DateTimeOffset.UtcNow.AddMinutes(_options.AccessTokenMinutes);
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.Key));
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new(JwtRegisteredClaimNames.Email, email),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            // Session binding: every protected request re-checks this refresh-token row, so
            // logout/revocation invalidates the access token immediately, not at JWT expiry.
            new(AuthClaimTypes.SessionId, sessionId.ToString()),
        };
        if (isPlatformAdmin)
        {
            // Operational claim only; the PlatformAdmin policy reads it, ordinary project
            // authorization never does.
            claims.Add(new Claim(AuthClaimTypes.PlatformAdmin, "true"));
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Expires = expires.UtcDateTime,
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256Signature),
        };
        var token = new JwtSecurityTokenHandler().CreateToken(descriptor);
        return (new JwtSecurityTokenHandler().WriteToken(token), expires);
    }

    public (string Token, string TokenHash) CreateRefreshToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        var token = Convert.ToBase64String(bytes);
        return (token, HashRefreshToken(token));
    }

    public string HashRefreshToken(string token) => HashToken(token);

    public (string Token, string TokenHash) CreateEmailVerificationToken()
    {
        // 256-bit random, Base64Url-encoded so the token travels safely inside email links.
        var bytes = RandomNumberGenerator.GetBytes(32);
        var token = Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        return (token, HashEmailVerificationToken(token));
    }

    public string HashEmailVerificationToken(string token) => HashToken(token);

    public (string Token, string TokenHash) CreatePasswordResetToken()
    {
        // 256-bit opaque token, URL-safe so it can live inside the frontend fragment.
        var bytes = RandomNumberGenerator.GetBytes(32);
        var token = Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        return (token, HashPasswordResetToken(token));
    }

    public string HashPasswordResetToken(string token) => HashToken(token);

    private static string HashToken(string token)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
