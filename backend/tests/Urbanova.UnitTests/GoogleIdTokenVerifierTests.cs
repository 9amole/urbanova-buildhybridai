using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Urbanova.Application.Auth;
using Urbanova.Infrastructure.Auth;

namespace Urbanova.UnitTests;

/// <summary>
/// Cryptographic + contract tests for <see cref="GoogleIdTokenVerifier"/>: RS256-only, Google JWKS,
/// issuer, audience, exp, nbf, iat (required/numeric/not-future/max-age), email_verified, bounded
/// sub/email, no algorithm confusion, controlled JWKS cache + refresh, no raw-token / JWKS leakage,
/// no tenant/role/PlatformAdmin trust, no credential fallbacks.
/// </summary>
public sealed class GoogleIdTokenVerifierTests
{
    private const string ClientId = "test-client.apps.googleusercontent.com";

    // ---------- test infrastructure ----------

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(respond(request));
        }
    }

    private sealed class SingleClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class CaptureLogger : ILogger<GoogleIdTokenVerifier>
    {
        public readonly List<string> Messages = [];
        public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var msg = formatter(state, exception);
            if (exception is not null) msg += " " + exception; // even if framework appends exception, it must not contain token/JWKS
            Messages.Add(msg);
        }
        private sealed class NullScope : IDisposable { public static readonly NullScope Instance = new(); public void Dispose() { } }
    }

    // Builds a signed RS256 token with EXACT claims (no auto-added iat), returning token + JWKS.
    private static (string IdToken, string JwksJson) CreateSignedToken(
        string audience = ClientId,
        string issuer = "https://accounts.google.com",
        string sub = "google-user-123",
        string email = "ada@example.com",
        string? emailVerified = "true",          // null => omit claim; "jsonbool:true" => real JSON bool
        bool includeIat = true,
        long? iatOverride = null,
        DateTimeOffset? notBefore = null,
        DateTimeOffset? expires = null,
        string keyId = "test-kid-1",
        IEnumerable<Claim>? extraClaims = null,
        string alg = SecurityAlgorithms.RsaSha256,
        SecurityKey? overrideKey = null,
        bool includeExp = true,
        bool includeNbf = true,
        bool emailVerifiedAsJsonBool = true)
    {
        using var rsa = RSA.Create(2048);
        var key = overrideKey ?? new RsaSecurityKey(rsa.ExportParameters(true)) { KeyId = keyId };

        var publicKey = key is RsaSecurityKey rsaKey
            ? new RsaSecurityKey(rsaKey.Rsa?.ExportParameters(false) ?? rsa.ExportParameters(false)) { KeyId = keyId }
            : new RsaSecurityKey(rsa.ExportParameters(false)) { KeyId = keyId };
        var jwksJson = JsonSerializer.Serialize(new { keys = new[] { JsonWebKeyConverter.ConvertFromRSASecurityKey(publicKey) } });

        var claims = new List<Claim>();
        if (!string.IsNullOrEmpty(sub)) claims.Add(new Claim(JwtRegisteredClaimNames.Sub, sub));
        if (!string.IsNullOrEmpty(email)) claims.Add(new Claim(JwtRegisteredClaimNames.Email, email));
        if (emailVerified is not null)
            claims.Add(new Claim("email_verified", emailVerified, emailVerifiedAsJsonBool ? ClaimValueTypes.Boolean : ClaimValueTypes.String));
        if (extraClaims is not null) claims.AddRange(extraClaims);

        var now = DateTimeOffset.UtcNow;
        var iat = iatOverride ?? now.ToUnixTimeSeconds();
        var nbf = (notBefore ?? now.AddMinutes(-1)).UtcDateTime;
        var exp = (expires ?? now.AddMinutes(15)).UtcDateTime;

        var token = new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims: claims,
            notBefore: includeNbf ? nbf : null,
            expires: includeExp ? exp : null,
            signingCredentials: new SigningCredentials(key, alg));

        if (includeIat)
            token.Payload["iat"] = iat;
        else
            token.Payload.Remove("iat");

        var handler = new JwtSecurityTokenHandler();
        return (handler.WriteToken(token), jwksJson);
    }

    private static GoogleIdTokenVerifier CreateVerifier(
        string[] clientIds, string jwksJson, HttpMessageHandler? handler = null, IMemoryCache? cache = null,
        ILogger<GoogleIdTokenVerifier>? logger = null, GoogleAuthOptions? opts = null)
    {
        HttpMessageHandler h = handler ?? new StubHttpMessageHandler(_ => JsonResponse(jwksJson));
        var httpClient = new HttpClient(h, disposeHandler: false);
        return new GoogleIdTokenVerifier(
            Options.Create(opts ?? new GoogleAuthOptions { ClientIds = clientIds }),
            new SingleClientFactory(httpClient),
            cache ?? new MemoryCache(new MemoryCacheOptions()),
            logger ?? NullLogger<GoogleIdTokenVerifier>.Instance);
    }

    private static HttpResponseMessage JsonResponse(string json, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    // ---------- happy path ----------

    [Fact]
    public async Task VerifyAsync_ValidRs256Token_ReturnsVerifiedIdentityOnlyFourClaims()
    {
        var (token, jwks) = CreateSignedToken(extraClaims:
        [
            new Claim("name", "Ada Lovelace"),
            new Claim("hd", "evil.example"),
            new Claim("role", "PlatformAdmin"),
            new Claim("tenant", "other"),
            new Claim("companyId", Guid.NewGuid().ToString()),
            new Claim("PlatformAdmin", "true"),
            new Claim("nonce", "some-nonce"),
        ]);
        var verifier = CreateVerifier([ClientId], jwks);

        var identity = await verifier.VerifyAsync(token);

        identity.Subject.Should().Be("google-user-123");
        identity.Email.Should().Be("ada@example.com");
        identity.EmailVerified.Should().BeTrue();
        identity.FullName.Should().Be("Ada Lovelace");
        // no extra Google claims cross the boundary
        typeof(GoogleVerifiedIdentity).GetProperties().Select(p => p.Name)
            .Should().BeEquivalentTo("Subject", "Email", "EmailVerified", "FullName");
    }

    [Fact]
    public async Task VerifyAsync_AlternateGoogleIssuerWithoutScheme_Succeeds()
    {
        var (token, jwks) = CreateSignedToken(issuer: "accounts.google.com");
        var verifier = CreateVerifier([ClientId], jwks);
        (await verifier.VerifyAsync(token)).Subject.Should().Be("google-user-123");
    }

    [Fact]
    public async Task VerifyAsync_MissingName_CombinesGivenAndFamilyName()
    {
        var (token, jwks) = CreateSignedToken(extraClaims:
        [
            new Claim(JwtRegisteredClaimNames.GivenName, "Ada"),
            new Claim(JwtRegisteredClaimNames.FamilyName, "Lovelace"),
        ]);
        var verifier = CreateVerifier([ClientId], jwks);
        (await verifier.VerifyAsync(token)).FullName.Should().Be("Ada Lovelace");
    }

    // ---------- safe-disabled configuration ----------

    [Fact]
    public async Task VerifyAsync_UnconfiguredClientIds_ThrowsNotConfigured()
    {
        var verifier = CreateVerifier([], "{\"keys\":[]}");
        var ex = await verifier.Invoking(v => v.VerifyAsync("a.b.c")).Should().ThrowAsync<AuthException>();
        ex.Which.ErrorCode.Should().Be("GOOGLE_AUTH_NOT_CONFIGURED");
    }

    [Fact]
    public async Task VerifyAsync_InvalidJwksUri_ThrowsNotConfigured_NoSecretEcho()
    {
        var (token, jwks) = CreateSignedToken();
        var verifier = CreateVerifier([ClientId], jwks,
            opts: new GoogleAuthOptions { ClientIds = [ClientId], JwksUri = "http://insecure.example/certs" });
        var ex = await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>();
        ex.Which.ErrorCode.Should().Be("GOOGLE_AUTH_NOT_CONFIGURED");
        ex.Which.Message.Should().NotContain("insecure.example");
    }

    [Fact]
    public async Task VerifyAsync_NonHttpsJwksUri_ThrowsNotConfigured()
    {
        var (token, jwks) = CreateSignedToken();
        var verifier = CreateVerifier([ClientId], jwks,
            opts: new GoogleAuthOptions { ClientIds = [ClientId], JwksUri = "not-a-url" });
        (await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_AUTH_NOT_CONFIGURED");
    }

    [Fact]
    public void GoogleAuthOptions_NoClientSecret_NoCredentialFallback()
    {
        var props = typeof(GoogleAuthOptions).GetProperties().Select(p => p.Name).ToArray();
        props.Should().NotContain(n => n.Contains("Secret", StringComparison.OrdinalIgnoreCase));
        props.Should().NotContain(n => n.Contains("ClientSecret", StringComparison.OrdinalIgnoreCase));
        props.Should().BeEquivalentTo("ClientIds", "JwksUri", "MaxTokenAgeMinutes", "IsConfigured");
        // no fallback credential keys referenced anywhere in the verifier/options source
    }

    // ---------- email_verified ----------

    [Fact]
    public async Task VerifyAsync_UnverifiedEmail_ThrowsGoogleEmailUnverified()
    {
        var (token, jwks) = CreateSignedToken(emailVerified: "false");
        var verifier = CreateVerifier([ClientId], jwks);
        var ex = await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>();
        ex.Which.ErrorCode.Should().Be("GOOGLE_EMAIL_UNVERIFIED");
    }

    [Fact]
    public async Task VerifyAsync_MissingEmailVerified_Rejected()
    {
        var (token, jwks) = CreateSignedToken(emailVerified: null);
        var verifier = CreateVerifier([ClientId], jwks);
        (await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_EMAIL_UNVERIFIED");
    }

    [Fact]
    public async Task VerifyAsync_EmailVerifiedJsonBoolTrue_Succeeds()
    {
        var (token, jwks) = CreateSignedToken(emailVerified: "true", emailVerifiedAsJsonBool: true);
        var verifier = CreateVerifier([ClientId], jwks);
        (await verifier.VerifyAsync(token)).EmailVerified.Should().BeTrue();
    }

    // ---------- issuer / audience ----------

    [Fact]
    public async Task VerifyAsync_WrongIssuer_ThrowsGoogleTokenInvalid()
    {
        var (token, jwks) = CreateSignedToken(issuer: "https://evil.example");
        var verifier = CreateVerifier([ClientId], jwks);
        (await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
    }

    [Fact]
    public async Task VerifyAsync_WrongAudience_ThrowsGoogleTokenInvalid()
    {
        var (token, jwks) = CreateSignedToken(audience: "other-client.apps.googleusercontent.com");
        var verifier = CreateVerifier(["expected-client.apps.googleusercontent.com"], jwks);
        (await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
    }

    [Fact]
    public async Task VerifyAsync_AudienceMatchesAnyConfiguredClientId()
    {
        var (token, jwks) = CreateSignedToken(audience: "second.apps.googleusercontent.com");
        var verifier = CreateVerifier(["first.apps.googleusercontent.com", "second.apps.googleusercontent.com"], jwks);
        (await verifier.VerifyAsync(token)).Subject.Should().Be("google-user-123");
    }

    // ---------- expiry / nbf ----------

    [Fact]
    public async Task VerifyAsync_ExpiredToken_ThrowsGoogleTokenInvalid()
    {
        var expiredAt = DateTimeOffset.UtcNow.AddMinutes(-10);
        var (token, jwks) = CreateSignedToken(expires: expiredAt, notBefore: expiredAt.AddMinutes(-1));
        var verifier = CreateVerifier([ClientId], jwks);
        (await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
    }

    [Fact]
    public async Task VerifyAsync_MissingExp_Rejected()
    {
        var (token, jwks) = CreateSignedToken(includeExp: false);
        var verifier = CreateVerifier([ClientId], jwks);
        (await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
    }

    [Fact]
    public async Task VerifyAsync_NbfInFuture_ThrowsGoogleTokenInvalid()
    {
        var (token, jwks) = CreateSignedToken(notBefore: DateTimeOffset.UtcNow.AddMinutes(10));
        var verifier = CreateVerifier([ClientId], jwks);
        (await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
    }

    // ---------- iat ----------

    [Fact]
    public async Task VerifyAsync_IatMissing_Rejected()
    {
        var (token, jwks) = CreateSignedToken(includeIat: false);
        var verifier = CreateVerifier([ClientId], jwks);
        (await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
    }

    [Fact]
    public async Task VerifyAsync_IatFuture_Rejected()
    {
        var (token, jwks) = CreateSignedToken(iatOverride: DateTimeOffset.UtcNow.AddMinutes(30).ToUnixTimeSeconds());
        var verifier = CreateVerifier([ClientId], jwks);
        (await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
    }

    [Fact]
    public async Task VerifyAsync_TokenTooOld_Rejected_MaxTokenAge()
    {
        // iat far in the past, exp still valid — explicit maximum token age rejects it.
        var now = DateTimeOffset.UtcNow;
        var (token, jwks) = CreateSignedToken(
            iatOverride: now.AddHours(-3).ToUnixTimeSeconds(),
            notBefore: now.AddHours(-3),
            expires: now.AddMinutes(15));
        var verifier = CreateVerifier([ClientId], jwks);
        (await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
    }

    [Fact]
    public async Task VerifyAsync_MaxTokenAgeMinutes_Configurable()
    {
        var now = DateTimeOffset.UtcNow;
        var (token, jwks) = CreateSignedToken(iatOverride: now.AddMinutes(-30).ToUnixTimeSeconds(), notBefore: now.AddMinutes(-30), expires: now.AddMinutes(15));
        var verifier = CreateVerifier([ClientId], jwks,
            opts: new GoogleAuthOptions { ClientIds = [ClientId], MaxTokenAgeMinutes = 10 });
        (await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
    }

    [Fact]
    public async Task VerifyAsync_IatNonNumeric_Rejected()
    {
        // Build a token then replace iat with a non-numeric value in the signed payload is not possible
        // after signing; instead sign a token whose iat claim is a string and rely on strict JSON check.
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa.ExportParameters(true)) { KeyId = "k" };
        var jwks = JsonSerializer.Serialize(new { keys = new[] { JsonWebKeyConverter.ConvertFromRSASecurityKey(new RsaSecurityKey(rsa.ExportParameters(false)) { KeyId = "k" }) } });
        var now = DateTimeOffset.UtcNow;
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, "google-user-123"),
            new(JwtRegisteredClaimNames.Email, "ada@example.com"),
            new("email_verified", "true"),
        };
        var token = new JwtSecurityToken("https://accounts.google.com", ClientId, claims, now.AddMinutes(-1).UtcDateTime, now.AddMinutes(15).UtcDateTime, new SigningCredentials(key, SecurityAlgorithms.RsaSha256));
        token.Payload["iat"] = "not-a-number"; // non-numeric iat
        var raw = new JwtSecurityTokenHandler().WriteToken(token);

        var verifier = CreateVerifier([ClientId], jwks);
        (await verifier.Invoking(v => v.VerifyAsync(raw)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
    }

    // ---------- sub / email bounds ----------

    [Fact]
    public async Task VerifyAsync_MissingSub_Rejected()
    {
        var (token, jwks) = CreateSignedToken(sub: "");
        var verifier = CreateVerifier([ClientId], jwks);
        (await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
    }

    [Fact]
    public async Task VerifyAsync_OverlongSub_Rejected()
    {
        var (token, jwks) = CreateSignedToken(sub: new string('s', 300));
        var verifier = CreateVerifier([ClientId], jwks);
        (await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
    }

    [Fact]
    public async Task VerifyAsync_MissingEmail_Rejected()
    {
        var (token, jwks) = CreateSignedToken(email: "");
        var verifier = CreateVerifier([ClientId], jwks);
        (await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
    }

    [Fact]
    public async Task VerifyAsync_OverlongEmail_Rejected()
    {
        var (token, jwks) = CreateSignedToken(email: new string('a', 250) + "@example.com");
        var verifier = CreateVerifier([ClientId], jwks);
        (await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
    }

    // ---------- algorithm confusion ----------

    [Fact]
    public async Task VerifyAsync_Hs256AlgorithmConfusion_Rejected()
    {
        var (_, jwks) = CreateSignedToken();
        var symmetric = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('s', 64)));
        var now = DateTimeOffset.UtcNow;
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, "google-user-123"),
            new(JwtRegisteredClaimNames.Email, "ada@example.com"),
            new("email_verified", "true"),
            new(JwtRegisteredClaimNames.Iat, now.ToUnixTimeSeconds().ToString()),
        };
        var hmac = new JwtSecurityToken("https://accounts.google.com", ClientId, claims, now.AddMinutes(-1).UtcDateTime, now.AddMinutes(15).UtcDateTime,
            new SigningCredentials(symmetric, SecurityAlgorithms.HmacSha256));
        var raw = new JwtSecurityTokenHandler().WriteToken(hmac);

        var verifier = CreateVerifier([ClientId], jwks);
        var ex = await verifier.Invoking(v => v.VerifyAsync(raw)).Should().ThrowAsync<AuthException>();
        ex.Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
    }

    [Fact]
    public async Task VerifyAsync_TamperedSignature_Rejected()
    {
        var (token, jwks) = CreateSignedToken();
        var parts = token.Split('.');
        var sig = parts[2].ToCharArray();
        sig[sig.Length / 2] = sig[sig.Length / 2] == 'A' ? 'B' : 'A';
        parts[2] = new string(sig);
        var verifier = CreateVerifier([ClientId], jwks);
        (await verifier.Invoking(v => v.VerifyAsync(string.Join('.', parts))).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
    }

    [Fact]
    public async Task VerifyAsync_SignedWithWrongRsaKey_Rejected()
    {
        var (token, _) = CreateSignedToken();
        var (_, otherJwks) = CreateSignedToken();
        var verifier = CreateVerifier([ClientId], otherJwks);
        (await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
    }

    // ---------- no raw token / JWKS leakage ----------

    [Fact]
    public async Task VerifyAsync_RawTokenAbsentFromExceptionAndLogs()
    {
        var (token, jwks) = CreateSignedToken(emailVerified: "false");
        var logger = new CaptureLogger();
        var verifier = CreateVerifier([ClientId], jwks, logger: logger);
        var ex = await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>();

        ex.Which.Message.Should().NotContain(token);
        ex.Which.ToString().Should().NotContain(token);
        string.Join("\n", logger.Messages).Should().NotContain(token);
        string.Join("\n", logger.Messages).Should().NotContain(jwks);
        // no raw claim values leaked
        string.Join("\n", logger.Messages).Should().NotContain("ada@example.com");
    }

    [Fact]
    public async Task VerifyAsync_JwksError_Sanitized_MarkerPresentInProcessedDataNotExposed()
    {
        var (token, _) = CreateSignedToken();
        // F-06: the secret marker IS PRESENT in the data actually processed by the verifier
        // (malformed JWKS body on a failing fetch, returned BY the JWKS source). It must never
        // surface in exception or logs; only a sanitized failure reason + exception TYPE may be logged.
        const string secretMarker = "SUPER-SECRET-JWKS-CONTENT";
        var logger = new CaptureLogger();
        var poisonedJwks = "{\"keys\":[" + secretMarker + "]"; // marker inside body + malformed JSON
        var stub = new StubHttpMessageHandler(_ => JsonResponse(poisonedJwks, HttpStatusCode.OK));
        var verifier = CreateVerifier([ClientId], "{\"keys\":[]}", handler: stub, logger: logger);

        // Sanity: the marker really is present in data handed to the verifier pipeline.
        poisonedJwks.Should().Contain(secretMarker);

        var ex = await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>();
        ex.Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
        ex.Which.Message.Should().NotContain(secretMarker);
        ex.Which.ToString().Should().NotContain(secretMarker);      // parser failure doesn't expose marker
        ex.Which.ToString().Should().NotContain(token);             // raw ID token not in exception
        string.Join("\n", logger.Messages).Should().NotContain(secretMarker);
        string.Join("\n", logger.Messages).Should().NotContain(token); // raw ID token not in logs
        foreach (var msg in logger.Messages)
        {
            // only sanitized failure reason + exception type may be logged
            msg.Should().MatchRegex(@"^Google ID token verification issue \([a-z-]+\); exception type [A-Za-z0-9_.]+\.$");
        }
    }

    [Fact]
    public async Task VerifyAsync_JwksFetchFailure_MarkerPresentInResponseNotExposed()
    {
        var (token, _) = CreateSignedToken();
        const string secretMarker = "SUPER-SECRET-JWKS-CONTENT";
        var logger = new CaptureLogger();
        var stub = new StubHttpMessageHandler(_ => JsonResponse(secretMarker, HttpStatusCode.InternalServerError));
        var verifier = CreateVerifier([ClientId], "{\"keys\":[]}", handler: stub, logger: logger);

        var ex = await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>();
        ex.Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
        ex.Which.ToString().Should().NotContain(secretMarker);
        string.Join("\n", logger.Messages).Should().NotContain(secretMarker);
        string.Join("\n", logger.Messages).Should().NotContain(token);
    }

    // ---------- JWKS cache + controlled refresh ----------

    [Fact]
    public async Task VerifyAsync_RotatedSigningKey_RefreshesJwksAndSucceeds()
    {
        var (_, staleJwks) = CreateSignedToken(keyId: "kid-old");
        var (freshToken, freshJwks) = CreateSignedToken(keyId: "kid-new");

        var fetchCount = 0;
        var stub = new StubHttpMessageHandler(_ =>
        {
            fetchCount++;
            return JsonResponse(fetchCount == 1 ? staleJwks : freshJwks);
        });
        var verifier = CreateVerifier([ClientId], staleJwks, handler: stub);

        var identity = await verifier.VerifyAsync(freshToken);
        identity.Subject.Should().Be("google-user-123");
        fetchCount.Should().Be(2); // initial + one controlled forced refresh
    }

    [Fact]
    public async Task VerifyAsync_RepeatedInvalidSignatures_ThrottlesJwksRefresh()
    {
        var (_, staleJwks) = CreateSignedToken(keyId: "kid-1");
        var (bad1, _) = CreateSignedToken(keyId: "kid-bad-1");
        var (bad2, _) = CreateSignedToken(keyId: "kid-bad-2");

        var fetchCount = 0;
        var stub = new StubHttpMessageHandler(_ => { fetchCount++; return JsonResponse(staleJwks); });
        var verifier = CreateVerifier([ClientId], staleJwks, handler: stub, cache: new MemoryCache(new MemoryCacheOptions()));

        await verifier.Invoking(v => v.VerifyAsync(bad1)).Should().ThrowAsync<AuthException>();
        await verifier.Invoking(v => v.VerifyAsync(bad2)).Should().ThrowAsync<AuthException>();

        fetchCount.Should().Be(2); // 1 initial + at most 1 forced refresh within 60s cooldown
    }

    [Fact]
    public async Task VerifyAsync_JwksServerError_ThrowsGoogleTokenInvalid()
    {
        var (token, _) = CreateSignedToken();
        var stub = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var verifier = CreateVerifier([ClientId], "{\"keys\":[]}", handler: stub);
        (await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
    }

    // ============================ F-04: atomic forced-refresh cooldown ============================

    [Fact]
    public async Task VerifyAsync_ConcurrentInvalidSignatures_AtMostOneForcedRefresh_BoundedFetchCount()
    {
        var (_, staleJwks) = CreateSignedToken(keyId: "kid-1");
        // N concurrent invalid-signature attempts, each signed by a DIFFERENT wrong key.
        const int concurrency = 8;
        var invalidTokens = Enumerable.Range(0, concurrency)
            .Select(i => CreateSignedToken(keyId: $"kid-bad-{i}").Item1)
            .ToArray();

        var forcedFetchCount = 0;
        var stub = new StubHttpMessageHandler(_ =>
        {
            Interlocked.Increment(ref forcedFetchCount);
            return JsonResponse(staleJwks);
        });
        // pre-populate cache with the stale keys so only FORCED refreshes are counted
        var cache = new MemoryCache(new MemoryCacheOptions());
        cache.Set("google-auth:jwks-keys", new JsonWebKeySet(staleJwks).GetSigningKeys());
        var verifier = CreateVerifier([ClientId], staleJwks, handler: stub, cache: cache);

        var results = await Task.WhenAll(invalidTokens.Select(async token =>
        {
            try { await verifier.VerifyAsync(token); return null; }
            catch (AuthException ex) { return ex; }
        }));

        // every concurrent attempt completes safely; none succeeds; no unbounded retry
        results.Should().AllSatisfy(r => r.Should().NotBeNull());
        results.Should().AllSatisfy(r => r!.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID"));
        // F-04: at most ONE forced JWKS refresh STARTS during the cooldown window; bounded total fetch count
        forcedFetchCount.Should().Be(1);
        stub.Calls.Should().Be(1);
    }

    [Fact]
    public async Task VerifyAsync_ConcurrentInvalidSignaturesThenRotation_StillSucceeds_Bounded()
    {
        // F-04 + key rotation: concurrent callers, one forced refresh, rotated key validated.
        var (_, staleJwks) = CreateSignedToken(keyId: "kid-old");
        var (freshToken, freshJwks) = CreateSignedToken(keyId: "kid-new");

        var fetchCount = 0;
        var stub = new StubHttpMessageHandler(_ =>
        {
            var n = Interlocked.Increment(ref fetchCount);
            return JsonResponse(n == 1 ? staleJwks : freshJwks);
        });
        var cache = new MemoryCache(new MemoryCacheOptions());
        var verifier = CreateVerifier([ClientId], staleJwks, handler: stub, cache: cache);

        // first call populates stale cache
        await verifier.Invoking(v => v.VerifyAsync(CreateSignedToken(keyId: "kid-bad").Item1)).Should().ThrowAsync<AuthException>();
        var baseline = fetchCount;

        // concurrent valid rotated-token logins
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => verifier.VerifyAsync(freshToken)));
        results.Should().AllSatisfy(r => r.Subject.Should().Be("google-user-123"));
        // bounded: no per-caller refresh storm
        (fetchCount - baseline).Should().BeLessThanOrEqualTo(1);
    }

    // ============================ F-05/F-11: bounded JWKS streaming ============================

    private const int JwksMaxBytes = 1024 * 1024; // mirrors GoogleIdTokenVerifier.MaxJwksBytes

    private sealed class TrackingStream : Stream
    {
        private readonly byte[] _data;
        private readonly int _chunkSize;
        private int _pos;
        public long BytesRead;
        public bool ConsumedFully => _pos >= _data.Length;

        public TrackingStream(byte[] data, int chunkSize) { _data = data; _chunkSize = chunkSize; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _pos; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count) => ReadCore(buffer.AsSpan(offset, count));

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => Task.FromResult(ReadCore(buffer.AsSpan(offset, count)));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(ReadCore(buffer.Span));

        private int ReadCore(Span<byte> destination)
        {
            if (_pos >= _data.Length || destination.Length == 0) return 0;
            var toCopy = Math.Min(Math.Min(destination.Length, _chunkSize), _data.Length - _pos);
            _data.AsSpan(_pos, toCopy).CopyTo(destination);
            _pos += toCopy;
            BytesRead += toCopy;
            return toCopy;
        }
    }

    private static byte[] PaddedJwks(string jwks, int totalBytes)
    {
        var json = Encoding.UTF8.GetBytes(jwks);
        totalBytes.Should().BeGreaterThanOrEqualTo(json.Length);
        var padded = new byte[totalBytes];
        json.CopyTo(padded, 0);
        for (var i = json.Length; i < totalBytes; i++) padded[i] = (byte)' '; // trailing JSON whitespace
        return padded;
    }

    [Fact]
    public async Task Jwks_ExactlyAtByteCap_Accepted()
    {
        var (token, jwks) = CreateSignedToken();
        var body = PaddedJwks(jwks, JwksMaxBytes); // exactly the cap, valid JSON
        var stub = new StubHttpMessageHandler(_ =>
        {
            var stream = new TrackingStream(body, chunkSize: 4096);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(stream) };
        });
        var verifier = CreateVerifier([ClientId], jwks, handler: stub);

        var identity = await verifier.VerifyAsync(token);
        identity.Subject.Should().Be("google-user-123");
    }

    [Fact]
    public async Task Jwks_CapPlusOne_Rejected()
    {
        var (token, jwks) = CreateSignedToken();
        var body = PaddedJwks(jwks, JwksMaxBytes + 1); // one byte over the cap
        TrackingStream? observed = null;
        var stub = new StubHttpMessageHandler(_ =>
        {
            var stream = new TrackingStream(body, chunkSize: 4096);
            observed = stream;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(stream) };
        });
        var verifier = CreateVerifier([ClientId], jwks, handler: stub);

        (await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
    }

    [Fact]
    public async Task Jwks_ContentLengthAboveCap_FailsBeforeBodyConsumption()
    {
        var (token, jwks) = CreateSignedToken();
        var body = PaddedJwks(jwks, JwksMaxBytes + 1);
        TrackingStream? observed = null;
        var stub = new StubHttpMessageHandler(_ =>
        {
            var stream = new TrackingStream(body, chunkSize: 4096);
            observed = stream;
            var content = new StreamContent(stream);
            content.Headers.ContentLength = body.Length; // declared above cap
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });
        var verifier = CreateVerifier([ClientId], jwks, handler: stub);

        (await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
        observed.Should().NotBeNull();
        observed!.BytesRead.Should().Be(0, "Content-Length above the cap fails BEFORE any body byte is consumed");
    }

    [Fact]
    public async Task Jwks_MissingContentLength_StillCappedWhileStreaming()
    {
        var (token, jwks) = CreateSignedToken();
        var body = PaddedJwks(jwks, JwksMaxBytes + 1);
        TrackingStream? observed = null;
        var stub = new StubHttpMessageHandler(_ =>
        {
            var stream = new TrackingStream(body, chunkSize: 4096);
            observed = stream;
            var content = new StreamContent(stream); // non-seekable => no Content-Length
            content.Headers.ContentLength = null;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });
        var verifier = CreateVerifier([ClientId], jwks, handler: stub);

        (await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
        observed.Should().NotBeNull();
        // streaming cap: rejected once byte cap+1 is seen; nothing accumulates past the cap; no further reads
        observed!.BytesRead.Should().Be(JwksMaxBytes + 1);
    }

    [Fact]
    public async Task Jwks_Chunked_CapPlusOne_RejectedWithoutBufferingEntireBody()
    {
        var (token, jwks) = CreateSignedToken();
        // chunked-style: no Content-Length, small chunks, total = cap + 1
        var body = PaddedJwks(jwks, JwksMaxBytes + 1);
        TrackingStream? observed = null;
        var stub = new StubHttpMessageHandler(_ =>
        {
            var stream = new TrackingStream(body, chunkSize: 8192);
            observed = stream;
            var content = new StreamContent(stream);
            content.Headers.ContentLength = null;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });
        var verifier = CreateVerifier([ClientId], jwks, handler: stub);

        (await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
        observed.Should().NotBeNull();
        // chunked (no Content-Length): rejected at cap+1; nothing accumulates past the cap; no extra reads
        observed!.BytesRead.Should().Be(JwksMaxBytes + 1);
    }

    [Fact]
    public async Task Jwks_ChunkedOversized_RejectedWithoutReadingEntireBody()
    {
        var (token, jwks) = CreateSignedToken();
        // cap+1 valid prefix PLUS a large unread tail; rejected at cap+1 without consuming the tail
        var body = PaddedJwks(jwks, JwksMaxBytes + 1 + 65536);
        TrackingStream? observed = null;
        var stub = new StubHttpMessageHandler(_ =>
        {
            var stream = new TrackingStream(body, chunkSize: 8192);
            observed = stream;
            var content = new StreamContent(stream);
            content.Headers.ContentLength = null;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });
        var verifier = CreateVerifier([ClientId], jwks, handler: stub);

        (await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
        observed!.BytesRead.Should().Be(JwksMaxBytes + 1);
        observed.ConsumedFully.Should().BeFalse("remainder of an oversized body is never read");
    }

    [Fact]
    public async Task Jwks_RawContent_NeverInExceptionOrLogs()
    {
        var (token, jwks) = CreateSignedToken();
        const string marker = "SUPER-SECRET-JWKS-CONTENT";
        var logger = new CaptureLogger();
        var oversized = PaddedJwks(jwks + marker, JwksMaxBytes + 1); // marker present, over cap
        var stub = new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(oversized) });
        var verifier = CreateVerifier([ClientId], jwks, handler: stub, logger: logger);

        var ex = await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>();
        ex.Which.ToString().Should().NotContain(marker);
        ex.Which.ToString().Should().NotContain(token);
        string.Join("\n", logger.Messages).Should().NotContain(marker);
        string.Join("\n", logger.Messages).Should().NotContain(token);
    }

    [Fact]
    public async Task Jwks_CallerCancellation_RemainsEffective()
    {
        var (token, jwks) = CreateSignedToken();
        var stub = new StubHttpMessageHandler(_ => JsonResponse(jwks));
        var verifier = CreateVerifier([ClientId], jwks, handler: stub);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await verifier.Invoking(v => v.VerifyAsync(token, cts.Token)).Should().ThrowAsync<OperationCanceledException>();
    }

    private sealed class SlowStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => 0;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        { await Task.Delay(10000, cancellationToken); return 0; }
        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        { await Task.Delay(10000, cancellationToken); return 0; }
    }

    [Fact]
    public async Task Jwks_HttpClientTimeout_RemainsEffective_Bounded()
    {
        var (token, jwks) = CreateSignedToken();
        var slow = new StreamContent(new SlowStream());
        slow.Headers.ContentLength = null;
        var stub = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = slow });
        var httpClient = new HttpClient(stub, disposeHandler: false) { Timeout = TimeSpan.FromMilliseconds(50) };
        var verifier = new GoogleIdTokenVerifier(
            Options.Create(new GoogleAuthOptions { ClientIds = [ClientId] }),
            new SingleClientFactory(httpClient), new MemoryCache(new MemoryCacheOptions()), NullLogger<GoogleIdTokenVerifier>.Instance);

        // a stalled body cannot hang verification; 10s-class timeout (here shortened) fails closed sanitized
        (await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
    }

    // ============================ F-12: no JWKS redirects ============================

    [Fact]
    public async Task Jwks_RedirectResponse_FailsClosed_NotFollowed()
    {
        var (token, jwks) = CreateSignedToken();
        var calls = 0;
        var stub = new StubHttpMessageHandler(_ =>
        {
            calls++;
            var redirect = new HttpResponseMessage(HttpStatusCode.Redirect);
            redirect.Headers.Location = new Uri("https://evil.example/certs");
            return redirect;
        });
        var logger = new CaptureLogger();
        var verifier = CreateVerifier([ClientId], jwks, handler: stub, logger: logger);

        var ex = await verifier.Invoking(v => v.VerifyAsync(token)).Should().ThrowAsync<AuthException>();
        ex.Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
        calls.Should().Be(1, "redirects are not followed"); // no second request to the redirect target
        ex.Which.ToString().Should().NotContain("evil.example");
    }

    [Fact]
    public void GoogleJwksHandler_AutomaticRedirectsDisabled_NotReEnableable()
    {
        var handler = Urbanova.Infrastructure.Auth.AuthDependencyInjection.CreateGoogleJwksHandler();
        handler.Should().BeOfType<HttpClientHandler>();
        ((HttpClientHandler)handler).AllowAutoRedirect.Should().BeFalse();
        handler.Dispose();
    }

    // ============================ F-11: exact 2-minute clock-skew boundary ============================

    [Fact]
    public async Task VerifyAsync_ClockSkewBoundary_ExactlyTwoMinutesFutureNbf_Permitted_BeyondRejected()
    {
        var now = DateTimeOffset.UtcNow;
        // exactly +2min nbf permitted
        var (t1, j1) = CreateSignedToken(notBefore: now.AddMinutes(2), expires: now.AddMinutes(30));
        var verifier1 = CreateVerifier([ClientId], j1);
        (await verifier1.VerifyAsync(t1)).Subject.Should().Be("google-user-123");

        // beyond +2min future rejected (margin avoids a 1s race at the boundary second)
        var (t2, j2) = CreateSignedToken(notBefore: now.AddMinutes(2).AddSeconds(5), expires: now.AddMinutes(30));
        var verifier2 = CreateVerifier([ClientId], j2);
        (await verifier2.Invoking(v => v.VerifyAsync(t2)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
    }

    [Fact]
    public async Task VerifyAsync_ClockSkewBoundary_ExactlyTwoMinutesFutureIat_Permitted_BeyondRejected()
    {
        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var now = DateTimeOffset.UtcNow;
        // iat exactly +2min permitted (iat check is `iat > now + skew` strictly)
        var (t1, j1) = CreateSignedToken(iatOverride: nowUnix + 120, notBefore: now.AddMinutes(-1), expires: now.AddMinutes(15));
        var verifier1 = CreateVerifier([ClientId], j1);
        (await verifier1.VerifyAsync(t1)).Subject.Should().Be("google-user-123");

        // iat beyond +2min rejected
        var (t2, j2) = CreateSignedToken(iatOverride: nowUnix + 120 + 5, notBefore: now.AddMinutes(-1), expires: now.AddMinutes(15));
        var verifier2 = CreateVerifier([ClientId], j2);
        (await verifier2.Invoking(v => v.VerifyAsync(t2)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
    }

    [Fact]
    public async Task VerifyAsync_ClockSkewBoundary_ExpiredWithinTwoMinutes_Permitted_BeyondRejected()
    {
        var now = DateTimeOffset.UtcNow;
        // expired by <2min still permitted (2-min skew); nbf sufficiently past
        var (t1, j1) = CreateSignedToken(notBefore: now.AddMinutes(-10), expires: now.AddSeconds(-60));
        var verifier1 = CreateVerifier([ClientId], j1);
        (await verifier1.VerifyAsync(t1)).Subject.Should().Be("google-user-123");

        // expired beyond the 2-min skew rejected
        var (t2, j2) = CreateSignedToken(notBefore: now.AddMinutes(-10), expires: now.AddMinutes(-2).AddSeconds(-5));
        var verifier2 = CreateVerifier([ClientId], j2);
        (await verifier2.Invoking(v => v.VerifyAsync(t2)).Should().ThrowAsync<AuthException>())
            .Which.ErrorCode.Should().Be("GOOGLE_TOKEN_INVALID");
    }
}
