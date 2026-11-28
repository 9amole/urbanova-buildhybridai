using System.IdentityModel.Tokens.Jwt;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Urbanova.Infrastructure.Auth;

namespace Urbanova.UnitTests;

/// <summary>Phase 3: token primitives. No DB — signing only.</summary>
public sealed class TokenServiceTests
{
    private const string TestKey = "phase3-unit-test-key-0123456789abcdef";

    private static TokenService Service() =>
        new(Options.Create(new JwtOptions
        {
            Issuer = "urbanova-test",
            Audience = "urbanova-api-test",
            Key = TestKey,
            AccessTokenMinutes = 30,
            RefreshTokenDays = 7,
        }));

    [Fact]
    public void AccessToken_ContainsSubClaimAndExpiry()
    {
        var userId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        var (token, expires) = Service().CreateAccessToken(userId, "a@b.c", sessionId, false);

        token.Should().NotBeNullOrWhiteSpace();
        expires.Should().BeCloseTo(DateTimeOffset.UtcNow.AddMinutes(30), TimeSpan.FromMinutes(2));

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token);
        jwt.Claims.Should().Contain(c => c.Type == JwtRegisteredClaimNames.Sub && c.Value == userId.ToString());
        jwt.Issuer.Should().Be("urbanova-test");
    }

    [Fact]
    public void AccessToken_IsSessionBound_AndCarriesPlatformAdminOnlyWhenGranted()
    {
        var userId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        var svc = Service();

        var (plain, _) = svc.CreateAccessToken(userId, "a@b.c", sessionId, false);
        var plainJwt = new JwtSecurityTokenHandler().ReadJwtToken(plain);
        plainJwt.Claims.Should().Contain(c => c.Type == "sid" && c.Value == sessionId.ToString());
        plainJwt.Claims.Should().NotContain(c => c.Type == "platform_admin");

        var (admin, _) = svc.CreateAccessToken(userId, "a@b.c", Guid.NewGuid(), true);
        var adminJwt = new JwtSecurityTokenHandler().ReadJwtToken(admin);
        adminJwt.Claims.Should().Contain(c => c.Type == "platform_admin" && c.Value == "true");
    }

    [Fact]
    public void AccessTokens_AreUniquePerCall()
    {
        var svc = Service();
        var userId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        var (t1, _) = svc.CreateAccessToken(userId, "a@b.c", sessionId, false);
        var (t2, _) = svc.CreateAccessToken(userId, "a@b.c", sessionId, false);
        t1.Should().NotBe(t2, "each token carries a fresh jti");
    }

    [Fact]
    public void RefreshToken_HashIsDeterministicHex()
    {
        var svc = Service();
        var (token, hash) = svc.CreateRefreshToken();

        token.Should().NotBeNullOrWhiteSpace();
        hash.Should().MatchRegex("^[0-9a-f]{64}$");
        svc.HashRefreshToken(token).Should().Be(hash);
    }

    [Fact]
    public void RefreshTokens_AreUnique()
    {
        var svc = Service();
        var (t1, h1) = svc.CreateRefreshToken();
        var (t2, h2) = svc.CreateRefreshToken();
        t1.Should().NotBe(t2);
        h1.Should().NotBe(h2);
    }

    [Fact]
    public void EmailVerificationToken_IsUrlSafe_WithDeterministicHash()
    {
        var svc = Service();
        var (token, hash) = svc.CreateEmailVerificationToken();

        // 32 random bytes Base64Url-encoded: 43 chars, safe inside email links.
        token.Should().MatchRegex("^[A-Za-z0-9_-]{43}$");
        hash.Should().MatchRegex("^[0-9a-f]{64}$");
        svc.HashEmailVerificationToken(token).Should().Be(hash);
    }

    [Fact]
    public void EmailVerificationTokens_AreUnique()
    {
        var svc = Service();
        var (t1, h1) = svc.CreateEmailVerificationToken();
        var (t2, h2) = svc.CreateEmailVerificationToken();
        t1.Should().NotBe(t2);
        h1.Should().NotBe(h2);
    }

    [Fact]
    public void PasswordResetToken_IsUrlSafe_WithDeterministicLowercaseHash()
    {
        var svc = Service();
        var (token, hash) = svc.CreatePasswordResetToken();

        token.Should().MatchRegex("^[A-Za-z0-9_-]{43}$");
        hash.Should().MatchRegex("^[0-9a-f]{64}$");
        hash.Should().Be(hash.ToLowerInvariant());
        svc.HashPasswordResetToken(token).Should().Be(hash);
        svc.HashPasswordResetToken("anything-else").Should().NotBe(hash);
    }

    [Fact]
    public void PasswordResetTokens_AreUnique()
    {
        var svc = Service();
        var (t1, h1) = svc.CreatePasswordResetToken();
        var (t2, h2) = svc.CreatePasswordResetToken();
        t1.Should().NotBe(t2);
        h1.Should().NotBe(h2);
    }
}
