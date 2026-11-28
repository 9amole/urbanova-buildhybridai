using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Application.Auth;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// VULN-004 over HTTP: wizard accounts are gated until the emailed single-use token is
/// redeemed; unverified sign-in is byte-parity with invalid credentials (same 401/423
/// progression, same lockout accounting); tokens are hash-only, single-use and expiring;
/// refresh never resurrects a pending-verification session. Emails are captured in memory
/// by <see cref="TestEmailSink"/> (wired through TestApp) — no SMTP, no drop files.
/// Each test rebuilds Urbanova_Test via migrations; the host never targets Urbanova_Dev.
/// </summary>
[Collection(IntegrationDbCollection.Name)]
public sealed class EmailVerificationTests : IntegrationDbTestBase
{
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;
    private TestEmailSink _email = null!;

    public EmailVerificationTests(IntegrationDbFixture fixture) : base(fixture)
    {
    }

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        _factory = Factory;
        _email = _factory.Services.GetRequiredService<TestEmailSink>();
        _client = CreateClient();
    }

    public override async Task DisposeAsync()
    {
        _client.Dispose();
        await base.DisposeAsync();
    }

    private static string UniqueEmail(string prefix) => $"{prefix}-{Guid.NewGuid():N}@example.com";

    private static RegisterWithCompanyRequest NewRequest(string email) => new(
        "Ada Lovelace",
        email,
        "Str0ng!Pass1",
        "Str0ng!Pass1",
        null,
        "Engineer",
        null,
        new CompanyRegistrationRequest(
            $"Firm {Guid.NewGuid():N}",
            "Consulting Office",
            "11-50",
            "Urban Planning",
            "United Arab Emirates",
            "Dubai",
            null,
            null));

    private Task<HttpResponseMessage> RegisterAsync(string email) =>
        _client.PostAsJsonAsync("/api/auth/register-with-company", NewRequest(email));

    /// <summary>Registers a wizard account and returns the raw token from the captured email.</summary>
    private async Task<string> RegisterAndCaptureTokenAsync(string email)
    {
        (await RegisterAsync(email)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        var message = await _email.WaitForMessageAsync(m => m.To == email);
        return TestEmailSink.ExtractVerificationToken(message);
    }

    private Task<HttpResponseMessage> VerifyAsync(string token) =>
        _client.PostAsJsonAsync("/api/auth/verify-email", new VerifyEmailRequest(token));

    private Task<HttpResponseMessage> LoginAsync(string email, string password) =>
        _client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));

    private static async Task<(string Code, string Detail)> ReadProblemAsync(HttpResponseMessage res)
    {
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        return (doc.RootElement.GetProperty("code").GetString()!,
            doc.RootElement.GetProperty("detail").GetString()!);
    }

    private AppDbContext NewDbContext() =>
        _factory.Services.CreateScope().ServiceProvider.GetRequiredService<AppDbContext>();

    private ITokenService TokenService =>
        _factory.Services.CreateScope().ServiceProvider.GetRequiredService<ITokenService>();

    [Fact]
    public async Task RegisterWithCompany_CreatesHashedSingleUseToken_AndDeliversEmail()
    {
        var email = UniqueEmail("verify-new");
        var token = await RegisterAndCaptureTokenAsync(email);

        await using var db = NewDbContext();
        var identity = await db.Users.SingleAsync(u => u.Email == email);
        identity.RequiresEmailVerification.Should().BeTrue();
        identity.EmailConfirmed.Should().BeFalse(
            "confirmation only happens when the emailed token is redeemed");

        var tokenRow = await db.EmailVerificationTokens.SingleAsync(t => t.UserId == identity.Id);
        tokenRow.ConsumedAt.Should().BeNull();
        tokenRow.ExpiresAt.Should().BeAfter(DateTimeOffset.UtcNow.AddHours(23));
        tokenRow.ExpiresAt.Should().BeBefore(DateTimeOffset.UtcNow.AddHours(25));
        tokenRow.TokenHash.Should().NotBe(token, "only the hash is stored — never the raw token");
        tokenRow.TokenHash.Should().MatchRegex("^[0-9a-f]{64}$");
        tokenRow.TokenHash.Should().Be(TokenService.HashEmailVerificationToken(token));
    }

    [Fact]
    public async Task DuplicateRegistration_SendsNoEmailAndCreatesNoToken()
    {
        var email = UniqueEmail("dup-token");
        await RegisterAndCaptureTokenAsync(email);

        var duplicate = await RegisterAsync(email);
        duplicate.StatusCode.Should().Be(HttpStatusCode.Accepted);

        // Synchronous check: the duplicate path never inserts a token row...
        await using var db = NewDbContext();
        var identity = await db.Users.SingleAsync(u => u.Email == email);
        (await db.EmailVerificationTokens.CountAsync(t => t.UserId == identity.Id)).Should().Be(1,
            "a duplicate registration must not mint a second verification token");

        // ...and no second email is ever queued (give the dispatcher a beat).
        await Task.Delay(200);
        _email.Snapshot().Count(m => m.To == email).Should().Be(1);
    }

    [Fact]
    public async Task Login_BeforeVerification_IsIndistinguishableFromInvalidCredentials()
    {
        var email = UniqueEmail("gate-parity");
        await RegisterAndCaptureTokenAsync(email);

        // Correct password on the UNVERIFIED account...
        var unverifiedCorrect = await LoginAsync(email, "Str0ng!Pass1");

        // ...versus wrong password on a VERIFIED (legacy) account.
        var legacyEmail = UniqueEmail("gate-legacy");
        (await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest(legacyEmail, "Str0ng!Pass1", "Legacy"))).StatusCode
            .Should().Be(HttpStatusCode.Created);
        var verifiedWrong = await LoginAsync(legacyEmail, "Wr0ng!Pass9");

        unverifiedCorrect.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        verifiedWrong.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var (codeUnverified, detailUnverified) = await ReadProblemAsync(unverifiedCorrect);
        var (codeVerified, detailVerified) = await ReadProblemAsync(verifiedWrong);
        codeUnverified.Should().Be("INVALID_CREDENTIALS");
        codeUnverified.Should().Be(codeVerified);
        detailUnverified.Should().Be(detailVerified,
            "an unverified account must answer exactly like a wrong password");
        (await unverifiedCorrect.Content.ReadAsStringAsync())
            .Should().NotContain("accessToken").And.NotContain("refreshToken");

        // Wrong password on the unverified account tells the same story.
        var unverifiedWrong = await LoginAsync(email, "Wr0ng!Pass9");
        unverifiedWrong.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var (codeWrong, detailWrong) = await ReadProblemAsync(unverifiedWrong);
        codeWrong.Should().Be("INVALID_CREDENTIALS");
        detailWrong.Should().Be(detailUnverified);
    }

    [Fact]
    public async Task Login_BeforeVerification_UsesTheSameLockoutProgression()
    {
        var email = UniqueEmail("gate-lockout");
        await RegisterAndCaptureTokenAsync(email);

        // Attempts 1–4: 401, identical to wrong-password behavior on any account — and a
        // correct password in the mix must NOT reset the counter (parity with Identity).
        for (var i = 0; i < 4; i++)
        {
            var res = await LoginAsync(email, i % 2 == 0 ? "Str0ng!Pass1" : "Wr0ng!Pass9");
            res.StatusCode.Should().Be(HttpStatusCode.Unauthorized,
                $"attempt {i + 1} must answer like a wrong password");
        }

        // The 5th attempt trips the shared Identity lockout (5 attempts / 15 min).
        var fifth = await LoginAsync(email, "Str0ng!Pass1");
        fifth.StatusCode.Should().Be((HttpStatusCode)423);
        (await ReadProblemAsync(fifth)).Code.Should().Be("ACCOUNT_LOCKED");

        // Even the correct password is rejected while locked — nothing issues tokens.
        var locked = await LoginAsync(email, "Str0ng!Pass1");
        locked.StatusCode.Should().Be((HttpStatusCode)423);
        (await locked.Content.ReadAsStringAsync()).Should().NotContain("accessToken");
    }

    [Fact]
    public async Task VerifyEmail_ActivatesAccount_IssuesNoTokens_ThenLoginAndRefreshWork()
    {
        var email = UniqueEmail("activate");
        var token = await RegisterAndCaptureTokenAsync(email);

        var verify = await VerifyAsync(token);
        verify.StatusCode.Should().Be(HttpStatusCode.OK);
        (await verify.Content.ReadAsStringAsync())
            .Should().NotContain("accessToken").And.NotContain("refreshToken");

        await using (var db = NewDbContext())
        {
            var identity = await db.Users.SingleAsync(u => u.Email == email);
            identity.RequiresEmailVerification.Should().BeFalse();
            identity.EmailConfirmed.Should().BeTrue();
            var tokenRow = await db.EmailVerificationTokens.SingleAsync(t => t.UserId == identity.Id);
            tokenRow.ConsumedAt.Should().NotBeNull("verification consumes the token atomically");
        }

        var login = await LoginAsync(email, "Str0ng!Pass1");
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = (await login.Content.ReadFromJsonAsync<AuthResponse>())!;
        auth.AccessToken.Should().NotBeNullOrWhiteSpace();
        auth.RefreshToken.Should().NotBeNullOrWhiteSpace();

        using var meReq = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        meReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        (await _client.SendAsync(meReq)).StatusCode.Should().Be(HttpStatusCode.OK);

        var refresh = await _client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(auth.RefreshToken));
        refresh.StatusCode.Should().Be(HttpStatusCode.OK);
        var rotated = (await refresh.Content.ReadFromJsonAsync<AuthResponse>())!;
        rotated.RefreshToken.Should().NotBe(auth.RefreshToken);
    }

    [Fact]
    public async Task VerifyEmail_ReuseUnknownAndExpired_ShareOneGenericFailure()
    {
        var email = UniqueEmail("reuse");
        var token = await RegisterAndCaptureTokenAsync(email);
        (await VerifyAsync(token)).StatusCode.Should().Be(HttpStatusCode.OK);

        // (a) Replay of the consumed token.
        var reuse = await VerifyAsync(token);

        // (b) Unknown token.
        var unknown = await VerifyAsync("definitely-not-a-real-token");

        // (c) Expired token (second account; expiry moved into the past in the DB).
        var expiredEmail = UniqueEmail("expired");
        var expiredToken = await RegisterAndCaptureTokenAsync(expiredEmail);
        await using (var db = NewDbContext())
        {
            var hash = TokenService.HashEmailVerificationToken(expiredToken);
            var row = await db.EmailVerificationTokens.SingleAsync(t => t.TokenHash == hash);
            row.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }
        var expired = await VerifyAsync(expiredToken);

        reuse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        unknown.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        expired.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var reuseProblem = await ReadProblemAsync(reuse);
        var unknownProblem = await ReadProblemAsync(unknown);
        var expiredProblem = await ReadProblemAsync(expired);
        reuseProblem.Code.Should().Be("VERIFICATION_INVALID");
        reuseProblem.Should().Be(unknownProblem);
        reuseProblem.Should().Be(expiredProblem,
            "consumed, unknown and expired tokens must be indistinguishable");

        // The failed attempts verified nothing.
        await using var check = NewDbContext();
        (await check.Users.SingleAsync(u => u.Email == expiredEmail))
            .RequiresEmailVerification.Should().BeTrue();
    }

    [Fact]
    public async Task Refresh_PendingVerificationAccount_IsRejectedWithoutRotation()
    {
        var email = UniqueEmail("refresh-gate");
        var token = await RegisterAndCaptureTokenAsync(email);
        (await VerifyAsync(token)).StatusCode.Should().Be(HttpStatusCode.OK);

        var login = await LoginAsync(email, "Str0ng!Pass1");
        var auth = (await login.Content.ReadFromJsonAsync<AuthResponse>())!;

        // Flip the account back into pending state (simulates any future re-flagging path).
        Guid userId;
        await using (var db = NewDbContext())
        {
            var identity = await db.Users.SingleAsync(u => u.Email == email);
            identity.RequiresEmailVerification = true;
            userId = identity.Id;
            await db.SaveChangesAsync();
        }

        var refresh = await _client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(auth.RefreshToken));
        refresh.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await refresh.Content.ReadAsStringAsync()).Should().Contain("INVALID_REFRESH_TOKEN");

        // No rotation happened: still exactly one refresh-token row for the account.
        await using var check = NewDbContext();
        (await check.RefreshTokens.CountAsync(t => t.UserId == userId)).Should().Be(1);
    }

    [Fact]
    public async Task LegacyRegister_IsNotSubjectToVerification_AndSendsNoEmail()
    {
        var email = UniqueEmail("legacy-exempt");
        var res = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest(email, "Str0ng!Pass1", "Legacy User"));
        res.StatusCode.Should().Be(HttpStatusCode.Created,
            "legacy register keeps its immediate-token contract");

        await using var db = NewDbContext();
        var identity = await db.Users.SingleAsync(u => u.Email == email);
        identity.RequiresEmailVerification.Should().BeFalse();

        (await LoginAsync(email, "Str0ng!Pass1")).StatusCode.Should().Be(HttpStatusCode.OK);

        await Task.Delay(200);
        _email.Snapshot().Should().NotContain(m => m.To == email,
            "the legacy flow must not send verification emails");
    }

    [Fact]
    public async Task VerifyEmail_EmptyToken_Returns400ValidationProblem()
    {
        var res = await VerifyAsync("");
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.Content.ReadAsStringAsync()).Should().Contain("Token");
    }
}
