using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Urbanova.Application.Auth;
using Urbanova.Domain;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Auth;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// End-to-end HTTP integration tests for POST /api/auth/google (no /api/v1/auth/google alias).
/// A stub <see cref="IGoogleTokenVerifier"/> isolates account-linking / session policy from
/// cryptography (covered in unit tests). Security regressions for the pending/unverified
/// account-takeover path, sub mismatch, old-session revocation, password preservation,
/// membership safety, no-claim-trust, safe-disabled and no token leakage are included.
/// </summary>
public sealed class GoogleAuthTests
{
    private const string Password = "Str0ng!Pass1";
    private const string AttackerPassword = "Attacker!Pass9";

    private sealed class StubGoogleTokenVerifier : IGoogleTokenVerifier
    {
        public Func<string, CancellationToken, Task<GoogleVerifiedIdentity>> Handler { get; set; } =
            (token, _) => Task.FromResult(new GoogleVerifiedIdentity(
                $"sub-{token}", "google.user@example.com", true, "Google User"));

        public Task<GoogleVerifiedIdentity> VerifyAsync(string idToken, CancellationToken ct = default) => Handler(idToken, ct);
    }

    private static string UniqueEmail(string prefix) => $"{prefix}-{Guid.NewGuid():N}@example.com";

    private static async Task<(WebApplicationFactory<Program> Factory, HttpClient Client, StubGoogleTokenVerifier Verifier)> CreateHostAsync(
        Action<IServiceCollection>? extra = null)
    {
        var verifier = new StubGoogleTokenVerifier();
        var factory = await ExclusiveTestDatabase.ResetAndCreateFactoryAsync(
            configureTestServices: services =>
            {
                services.RemoveAll<IGoogleTokenVerifier>();
                services.AddSingleton<IGoogleTokenVerifier>(verifier);
                extra?.Invoke(services);
            });
        return (factory, factory.CreateClient(), verifier);
    }

    private static Task<HttpResponseMessage> GoogleAsync(HttpClient client, string token = "h.p.s") =>
        client.PostAsJsonAsync("/api/auth/google", new GoogleLoginRequest(token));

    // ---------- basic contract ----------

    [Fact]
    public async Task GoogleLogin_NewUser_CreatesPasswordlessVerifiedAccountLinksSubAndIssuesWorkingSession()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory;
        using var __ = client;

        var email = UniqueEmail("gnew");
        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("google-sub-001", email, true, "Nadia Hassan"));

        var res = await GoogleAsync(client);
        res.StatusCode.Should().Be(HttpStatusCode.OK);

        var body = await res.Content.ReadFromJsonAsync<AuthResponse>();
        body.Should().NotBeNull();
        body!.Email.Should().Be(email);
        body.AccessToken.Should().NotBeNullOrWhiteSpace();
        body.RefreshToken.Should().NotBeNullOrWhiteSpace();

        // no raw Google token in response
        var raw = await res.Content.ReadAsStringAsync();
        raw.Should().NotContain("h.p.s");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.AccessToken);
        var meRes = await client.GetAsync("/api/auth/me");
        meRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var me = await meRes.Content.ReadFromJsonAsync<CurrentUserResponse>();
        me!.UserId.Should().Be(body.UserId);
        me.DisplayName.Should().Be("Nadia Hassan");
        me.Company.Should().BeNull();
        me.Role.Should().BeNull();

        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<UrbanovaIdentityUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var identityUser = await users.FindByLoginAsync("Google", "google-sub-001");
        identityUser.Should().NotBeNull();
        identityUser!.EmailConfirmed.Should().BeTrue();
        identityUser.RequiresEmailVerification.Should().BeFalse();
        (await users.HasPasswordAsync(identityUser)).Should().BeFalse();      // no password
        identityUser.IsPlatformAdmin.Should().BeFalse();                      // no platform admin

        var domainUser = await db.DomainUsers.AsNoTracking().SingleAsync(u => u.Id == body.UserId);
        domainUser.Status.Should().Be(AccountStatus.Active);
        domainUser.EmailVerifiedAt.Should().NotBeNull();
        domainUser.LastLoginAt.Should().NotBeNull();
        domainUser.CompanyId.Should().BeNull();                               // no company
        (await db.OrganizationMemberships.CountAsync(m => m.UserId == body.UserId)).Should().Be(0); // no membership
    }

    [Fact]
    public async Task GoogleLogin_ReturningUser_ReusesExistingAccountWithoutDuplication()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory;
        using var __ = client;

        var email = UniqueEmail("gret");
        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("google-sub-return", email, true, "Returning User"));

        var first = await (await GoogleAsync(client, "h.p.1")).Content.ReadFromJsonAsync<AuthResponse>();
        var second = await (await GoogleAsync(client, "h.p.2")).Content.ReadFromJsonAsync<AuthResponse>();

        second!.UserId.Should().Be(first!.UserId);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.DomainUsers.CountAsync(u => u.Email == email)).Should().Be(1);
    }

    [Fact]
    public async Task GoogleLogin_ExistingPasswordUserWithDifferentEmailCase_AutoLinksWithoutDuplicate_PasswordPreserved()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory;
        using var __ = client;

        var email = UniqueEmail("gcase").ToLowerInvariant();
        var regRes = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, Password, "Case User"));
        regRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var regBody = await regRes.Content.ReadFromJsonAsync<AuthResponse>();

        // make it active + verified (legacy register is unverified; verify directly)
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Users.Where(u => u.Id == regBody!.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailConfirmed, true));
            await db.DomainUsers.Where(u => u.Id == regBody.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, AccountStatus.Active));
        }

        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("google-sub-case", email.ToUpperInvariant(), true, "Case User"));

        var googleRes = await GoogleAsync(client, "h.p.case");
        googleRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var googleBody = await googleRes.Content.ReadFromJsonAsync<AuthResponse>();
        googleBody!.UserId.Should().Be(regBody!.UserId);

        // active verified user password remains valid after legitimate linking
        var pwRes = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, Password));
        pwRes.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GoogleLogin_ActiveVerifiedUser_PreservesPasswordMembershipsRolesTenantAdmin()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory;
        using var __ = client;

        var email = UniqueEmail("active");
        var regRes = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, Password, "Active User"));
        var regBody = (await regRes.Content.ReadFromJsonAsync<AuthResponse>())!;

        // make active + verified
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Users.Where(u => u.Id == regBody.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailConfirmed, true));
        }

        Guid membershipCompany = Guid.NewGuid();
        Guid? originalCompanyId;
        string? originalRole;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            // seed a company + active membership + role + tenant + admin flag to prove nothing changes
            db.Companies.Add(new Company { Id = membershipCompany, Name = "Acme", CreatedBy = regBody.UserId });
            db.OrganizationMemberships.Add(new OrganizationMembership { CompanyId = membershipCompany, UserId = regBody.UserId, Role = OrganizationRole.Admin, CreatedBy = regBody.UserId });
            await db.SaveChangesAsync();
            await db.DomainUsers.Where(u => u.Id == regBody.UserId)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.CompanyId, membershipCompany).SetProperty(u => u.Role, "Architect"));
            await db.Users.Where(u => u.Id == regBody.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsPlatformAdmin, true));
            originalCompanyId = membershipCompany; originalRole = "Architect";
        }

        // attempt to inject authorization via claims is impossible — GoogleVerifiedIdentity has only 4 fields
        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity(
            "google-sub-active", email, true, "Active User"));

        var googleRes = await GoogleAsync(client);
        googleRes.StatusCode.Should().Be(HttpStatusCode.OK);

        using var check = factory.Services.CreateScope();
        var db2 = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var users = check.ServiceProvider.GetRequiredService<UserManager<UrbanovaIdentityUser>>();
        var identity = await users.FindByIdAsync(regBody.UserId.ToString());
        (await users.HasPasswordAsync(identity!)).Should().BeTrue();   // password preserved
        identity!.IsPlatformAdmin.Should().BeTrue();                  // unchanged (Google can't grant; can't revoke either)
        var domain = await db2.DomainUsers.AsNoTracking().SingleAsync(u => u.Id == regBody.UserId);
        domain.CompanyId.Should().Be(originalCompanyId);              // tenant unchanged
        domain.Role.Should().Be(originalRole);                        // role unchanged
        var membership = await db2.OrganizationMemberships.AsNoTracking().SingleAsync(m => m.UserId == regBody.UserId);
        membership.Role.Should().Be(OrganizationRole.Admin);          // authorized membership preserved
    }

    [Fact]
    public async Task GoogleLogin_NoV1Alias_Returns404()
    {
        var (factory, client, _) = await CreateHostAsync();
        using var _ = factory; using var __ = client;
        var res = await client.PostAsJsonAsync("/api/v1/auth/google", new GoogleLoginRequest("h.p.s"));
        // F-06: no /api/v1/auth/google alias exists; EXACTLY 404 Not Found (never 401, never success).
        res.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GoogleLogin_WhenClientIdsUnconfigured_Returns503ServiceUnavailable()
    {
        // no stub verifier; real GoogleIdTokenVerifier with empty ClientIds (safe-disabled)
        using var factory = await ExclusiveTestDatabase.ResetAndCreateFactoryAsync(
            configureTestServices: services => services.Configure<GoogleAuthOptions>(o => o.ClientIds = []));
        using var client = factory.CreateClient();

        var res = await GoogleAsync(client);
        res.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetString().Should().Be("GOOGLE_AUTH_NOT_CONFIGURED");
    }

    [Fact]
    public async Task GoogleLogin_InvalidTokenOrUnverifiedEmail_Returns401Unauthorized()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory; using var __ = client;

        verifier.Handler = (_, _) => throw new AuthException("GOOGLE_EMAIL_UNVERIFIED", "Your Google email address must be verified before signing in.");
        var res = await GoogleAsync(client, "h.p.bad");
        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetString().Should().Be("GOOGLE_EMAIL_UNVERIFIED");
    }

    [Fact]
    public async Task GoogleLogin_EmptyBody_Returns400ValidationProblem()
    {
        var (factory, client, _) = await CreateHostAsync();
        using var _ = factory; using var __ = client;
        var res = await client.PostAsJsonAsync("/api/auth/google", new { });
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ---------- GOOGLE_ACCOUNT_MISMATCH ----------

    [Fact]
    public async Task GoogleLogin_DifferentGoogleSubjectForAlreadyLinkedEmail_Returns403Mismatch()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory; using var __ = client;

        var email = UniqueEmail("gmismatch");
        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("google-sub-original", email, true, "Original Owner"));
        (await GoogleAsync(client, "h.p.1")).StatusCode.Should().Be(HttpStatusCode.OK);

        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("google-sub-different", email, true, "Another Account"));
        var conflictRes = await GoogleAsync(client, "h.p.2");
        conflictRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var doc = JsonDocument.Parse(await conflictRes.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetString().Should().Be("GOOGLE_ACCOUNT_MISMATCH");
    }

    // ---------- account status / lockout ----------

    [Fact]
    public async Task GoogleLogin_SuspendedAccount_Returns403Forbidden()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory; using var __ = client;

        var email = UniqueEmail("gsusp");
        var regRes = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, Password, "Suspended User"));
        var regBody = (await regRes.Content.ReadFromJsonAsync<AuthResponse>())!;

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Users.Where(u => u.Id == regBody.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, AccountStatus.Suspended).SetProperty(u => u.EmailConfirmed, true));
            await db.DomainUsers.Where(u => u.Id == regBody.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, AccountStatus.Suspended));
        }

        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("google-sub-susp", email, true, "Suspended User"));
        var res = await GoogleAsync(client, "h.p.susp");
        res.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetString().Should().Be("ACCOUNT_UNAVAILABLE");
    }

    [Fact]
    public async Task GoogleLogin_DeactivatedAccount_Returns403Forbidden()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory; using var __ = client;

        var email = UniqueEmail("gdeact");
        var regRes = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, Password, "Deactivated User"));
        var regBody = (await regRes.Content.ReadFromJsonAsync<AuthResponse>())!;

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Users.Where(u => u.Id == regBody.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, AccountStatus.Deactivated).SetProperty(u => u.EmailConfirmed, true));
            await db.DomainUsers.Where(u => u.Id == regBody.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, AccountStatus.Deactivated));
        }

        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("google-sub-deact", email, true, "Deactivated User"));
        var res = await GoogleAsync(client, "h.p.deact");
        res.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetString().Should().Be("ACCOUNT_UNAVAILABLE");
    }

    [Fact]
    public async Task GoogleLogin_LockedOutAccount_Returns423Locked()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory; using var __ = client;

        var email = UniqueEmail("glock");
        var regRes = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, Password, "Locked User"));
        var regBody = (await regRes.Content.ReadFromJsonAsync<AuthResponse>())!;

        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<UrbanovaIdentityUser>>();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = await users.FindByEmailAsync(email);
            await users.SetLockoutEnabledAsync(user!, true);
            await users.SetLockoutEndDateAsync(user!, DateTimeOffset.UtcNow.AddMinutes(15));
            await db.Users.Where(u => u.Id == regBody.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailConfirmed, true));
        }

        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("google-sub-lock", email, true, "Locked User"));
        var res = await GoogleAsync(client, "h.p.lock");
        res.StatusCode.Should().Be(HttpStatusCode.Locked);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetString().Should().Be("ACCOUNT_LOCKED");
    }

    // ============================ ACCOUNT-LINKING SECURITY ============================

    /// <summary>
    /// Attack: attacker pre-registers victim email with attacker-owned password; victim signs in
    /// with verified Google. Legacy register creates an ACTIVE but UNVERIFIED account with no
    /// membership + an attacker session. Safe transition must NOT retain attacker password/session.
    /// </summary>
    [Fact]
    public async Task GoogleLogin_PendingUnverifiedAttackerPreRegistration_SafeTransition_AttackerCannotRetainPasswordOrSession()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory; using var __ = client;

        var email = UniqueEmail("attacker-pre").ToLowerInvariant();

        // attacker pre-registers victim email with attacker-owned password (legacy register; no company/membership)
        var attackerClient = factory.CreateClient();
        var reg = await attackerClient.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, AttackerPassword, "Attacker"));
        reg.StatusCode.Should().Be(HttpStatusCode.Created);
        var attackerAuth = (await reg.Content.ReadFromJsonAsync<AuthResponse>())!;
        // attacker has an old session (legacy unverified can sign in)
        var attackerAccess = attackerAuth.AccessToken;
        var attackerRefresh = attackerAuth.RefreshToken;

        // verify attacker session works before victim's Google sign-in
        attackerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", attackerAccess);
        (await attackerClient.GetAsync("/api/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);

        // victim signs in with verified Google (same email)
        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("victim-google-sub", email, true, "Victim"));
        var googleRes = await GoogleAsync(client, "h.p.victim");
        googleRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var victim = (await googleRes.Content.ReadFromJsonAsync<AuthResponse>())!;
        victim.UserId.Should().Be(attackerAuth.UserId); // same account, safe transition

        // (a) attacker-owned password removed — attacker cannot password-login
        var pw = await attackerClient.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, AttackerPassword));
        pw.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // (b) old sessions revoked — attacker's old access token rejected
        (await attackerClient.GetAsync("/api/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        // (c) old refresh token revoked
        var refresh = await attackerClient.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(attackerRefresh));
        refresh.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // (d) no password on account; passwordless until reset
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<UrbanovaIdentityUser>>();
        var identity = await users.FindByEmailAsync(email);
        (await users.HasPasswordAsync(identity!)).Should().BeFalse();
        identity!.EmailConfirmed.Should().BeTrue();
        identity.Status.Should().Be(AccountStatus.Active);

        // account still active (victim); passwordless until reset
    }

    /// <summary>
    /// Attacker organization membership created during UNVERIFIED registration cannot become
    /// trusted through Google linking. Current-main register-with-company creates a pending
    /// account + owned company + active Owner membership + attacker password. Cannot prove safe →
    /// FAIL CLOSED with stable error; no activation, no linking, no membership change.
    /// </summary>
    [Fact]
    public async Task GoogleLogin_PendingAccountWithUnverifiedMembership_FailsClosed()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory; using var __ = client;

        var email = UniqueEmail("attacker-member").ToLowerInvariant();

        // attacker pre-registers victim email via multi-step wizard (creates pending + owned company + Owner membership)
        var attackerClient = factory.CreateClient();
        var regRes = await attackerClient.PostAsJsonAsync("/api/auth/register-with-company", new RegisterWithCompanyRequest(
            "Attacker", email, AttackerPassword, AttackerPassword, null, "Engineer", null,
            new CompanyRegistrationRequest($"Firm {Guid.NewGuid():N}", "Consulting Office", "11-50", "Urban Planning", "United Arab Emirates", "Dubai", null, null)));
        regRes.StatusCode.Should().Be(HttpStatusCode.Accepted);

        Guid userId;
        int membershipsBefore;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var u = await db.Users.SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
            userId = u.Id;
            membershipsBefore = await db.OrganizationMemberships.CountAsync(m => m.UserId == userId);
            membershipsBefore.Should().BeGreaterThan(0); // unverified registration created membership
        }

        // victim signs in with verified Google
        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("victim-google-sub", email, true, "Victim"));
        var googleRes = await GoogleAsync(client, "h.p.victim");
        googleRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var doc = JsonDocument.Parse(await googleRes.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetString().Should().Be("GOOGLE_PENDING_ACCOUNT_REQUIRES_RECOVERY");

        // nothing changed: not activated, not linked, membership untouched, password intact
        using var check = factory.Services.CreateScope();
        var db2 = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var users = check.ServiceProvider.GetRequiredService<UserManager<UrbanovaIdentityUser>>();
        var identity = await users.FindByIdAsync(userId.ToString());
        identity!.Status.Should().Be(AccountStatus.PendingVerification);
        identity.RequiresEmailVerification.Should().BeTrue();
        identity.EmailConfirmed.Should().BeFalse();
        (await users.HasPasswordAsync(identity)).Should().BeTrue();   // attacker password NOT removed on fail-closed
        (await users.FindByLoginAsync("Google", "victim-google-sub")).Should().BeNull(); // no Google link
        (await db2.OrganizationMemberships.CountAsync(m => m.UserId == userId)).Should().Be(membershipsBefore); // membership untouched
    }

    /// <summary>Pending/unverified transition revokes all old refresh sessions before issuing the Google session;
    /// old access tokens are rejected via ValidateLiveSessionAsync + revoked sid.</summary>
    [Fact]
    public async Task GoogleLogin_PendingUnverifiedTransition_OldSessionsRejected()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory; using var __ = client;

        var email = UniqueEmail("oldsession").ToLowerInvariant();
        var attackerClient = factory.CreateClient();
        var reg = await attackerClient.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, AttackerPassword, "Attacker"));
        var attackerAuth = (await reg.Content.ReadFromJsonAsync<AuthResponse>())!;
        attackerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", attackerAuth.AccessToken);

        // capture old refresh session id
        Guid oldSessionId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            oldSessionId = await db.RefreshTokens.Where(r => r.UserId == attackerAuth.UserId).Select(r => r.Id).SingleAsync();
        }

        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("victim-sub", email, true, "Victim"));
        (await GoogleAsync(client)).StatusCode.Should().Be(HttpStatusCode.OK);

        using var check = factory.Services.CreateScope();
        var db2 = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var old = await db2.RefreshTokens.AsNoTracking().SingleAsync(r => r.Id == oldSessionId);
        old.RevokedAt.Should().NotBeNull();                       // revoked in DB

        // old access token no longer accepted (live sid check)
        (await attackerClient.GetAsync("/api/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        // old refresh no longer accepted
        (await attackerClient.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(attackerAuth.RefreshToken))).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>Pending verification tokens + OTP challenges are invalidated on safe pending transition.</summary>
    [Fact]
    public async Task GoogleLogin_PendingUnverifiedTransition_InvalidatesVerificationTokensAndOtp()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory; using var __ = client;

        var email = UniqueEmail("pendtok").ToLowerInvariant();
        var attackerClient = factory.CreateClient();
        // legacy register creates active+unconfirmed no membership; but it doesn't create verification tokens.
        // create a pending account WITHOUT membership but WITH verification token manually:
        await attackerClient.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, AttackerPassword, "Attacker"));

        Guid userId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var u = await db.Users.SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
            userId = u.Id;
            // mark pending + add verification token + OTP (no membership)
            await db.Users.Where(x => x.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(x => x.EmailConfirmed, false).SetProperty(x => x.RequiresEmailVerification, true).SetProperty(x => x.Status, AccountStatus.PendingVerification));
            await db.DomainUsers.Where(x => x.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, AccountStatus.PendingVerification));
            db.EmailVerificationTokens.Add(new EmailVerificationToken { UserId = userId, TokenHash = "abc", ExpiresAt = DateTimeOffset.UtcNow.AddHours(1), CreatedBy = userId });
            db.EmailOtpChallenges.Add(new EmailOtpChallenge { UserId = userId, CodeHash = "def", ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(10), AttemptCount = 0, CreatedBy = userId });
            await db.SaveChangesAsync();
        }

        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("victim-sub", email, true, "Victim"));
        (await GoogleAsync(client)).StatusCode.Should().Be(HttpStatusCode.OK);

        using var check = factory.Services.CreateScope();
        var db2 = check.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db2.EmailVerificationTokens.AnyAsync(t => t.UserId == userId && t.ConsumedAt == null)).Should().BeFalse();
        (await db2.EmailOtpChallenges.AnyAsync(c => c.UserId == userId && c.ConsumedAt == null && c.InvalidatedAt == null)).Should().BeFalse();
    }

    // ============================ PASSWORDLESS ============================

    [Fact]
    public async Task GoogleLogin_PasswordlessUser_ChangePassword_Returns400WithoutLockout()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory; using var __ = client;

        var email = UniqueEmail("gnopass");
        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("google-sub-nopass", email, true, "Passwordless User"));

        var loginRes = await GoogleAsync(client, "h.p.np");
        var authBody = (await loginRes.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", authBody.AccessToken);

        var changeRes = await client.PostAsJsonAsync("/api/auth/change-password", new ChangePasswordRequest("DummyCur1!", "NewStr0ng!Pass123", "NewStr0ng!Pass123"));
        changeRes.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var doc = JsonDocument.Parse(await changeRes.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetString().Should().Be("PASSWORD_NOT_SET");

        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<UrbanovaIdentityUser>>();
        var user = await users.FindByIdAsync(authBody.UserId.ToString());
        (await users.GetAccessFailedCountAsync(user!)).Should().Be(0);
    }

    [Fact]
    public async Task GoogleLogin_PasswordlessUser_PasswordLogin_Returns401InvalidCredentials()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory; using var __ = client;

        var email = UniqueEmail("gpwnone");
        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("google-sub-pwnone", email, true, "Google Only User"));
        (await GoogleAsync(client, "h.p.only")).StatusCode.Should().Be(HttpStatusCode.OK);

        var pwRes = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, "SomePass!123"));
        pwRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var doc = JsonDocument.Parse(await pwRes.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("code").GetString().Should().Be("INVALID_CREDENTIALS");
    }

    [Fact]
    public async Task GoogleLogin_PasswordlessUser_RefreshAndLogout_RevokesSessionImmediately()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory; using var __ = client;

        var email = UniqueEmail("grefresh");
        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("google-sub-ref", email, true, "Refresh User"));

        var initial = (await (await GoogleAsync(client, "h.p.ref")).Content.ReadFromJsonAsync<AuthResponse>())!;

        var refreshRes = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(initial.RefreshToken));
        refreshRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var rotated = (await refreshRes.Content.ReadFromJsonAsync<AuthResponse>())!;
        rotated.RefreshToken.Should().NotBe(initial.RefreshToken);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", rotated.AccessToken);
        (await client.GetAsync("/api/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await client.PostAsync("/api/auth/logout", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync("/api/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GoogleLogin_PasswordlessUser_ForgotAndResetPassword_EnablesPasswordLoginAlongsideGoogle()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory; using var __ = client;

        var email = UniqueEmail("greset");
        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("google-sub-rst", email, true, "Resettable User"));
        (await GoogleAsync(client, "h.p.rst")).StatusCode.Should().Be(HttpStatusCode.OK);

        var forgotRes = await client.PostAsJsonAsync("/api/auth/forgot-password", new ForgotPasswordRequest(email));
        forgotRes.StatusCode.Should().Be(HttpStatusCode.Accepted);

        var emailSink = factory.Services.GetRequiredService<TestEmailSink>();
        var mail = await emailSink.WaitForMessageAsync(m => m.To == email && m.Subject.Contains("Reset", StringComparison.OrdinalIgnoreCase));
        var resetToken = TestEmailSink.ExtractPasswordResetToken(mail);

        const string newPassword = "Str0ng!NewPass99";
        var resetRes = await client.PostAsJsonAsync("/api/auth/reset-password", new ResetPasswordRequest(resetToken, newPassword, newPassword));
        resetRes.StatusCode.Should().Be(HttpStatusCode.OK);

        (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, newPassword))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await GoogleAsync(client, "h.p.rst2")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ============================ AUDIT / NO LEAKAGE ============================

    [Fact]
    public async Task GoogleLogin_AuditRecords_NoSecrets_NoSub_NoRawClaims_AndStableErrorCodes()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory; using var __ = client;

        var email = UniqueEmail("audit").ToLowerInvariant();
        const string secretToken = "eyJhbGciOiJSUzI1NiJ9.SECRET-PAYLOAD-VALUE.sigSECRET";
        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("SUPER-SECRET-GOOGLE-SUB", email, true, "Audit User"));

        (await GoogleAsync(client, secretToken)).StatusCode.Should().Be(HttpStatusCode.OK);
        // a failure too
        verifier.Handler = (_, _) => throw new AuthException("GOOGLE_TOKEN_INVALID", "Invalid or expired Google sign-in token.");
        (await GoogleAsync(client, secretToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var logs = await db.AuditLogs.AsNoTracking().Where(a => a.Action.StartsWith("GOOGLE_")).ToListAsync();
        logs.Should().NotBeEmpty();
        logs.Should().Contain(l => l.Action == "GOOGLE_LOGIN_SUCCEEDED");
        logs.Should().Contain(l => l.Action == "GOOGLE_LOGIN_FAILED" && l.Outcome == "Failure");

        foreach (var log in logs)
        {
            var text = (log.MetadataJson ?? "") + log.Action;
            text.Should().NotContain(secretToken);
            text.Should().NotContain("SECRET-PAYLOAD-VALUE");
            text.Should().NotContain("sigSECRET");
            text.Should().NotContain("SUPER-SECRET-GOOGLE-SUB");   // Google sub never audited
            text.Should().NotContain("email_verified");            // not audited
            text.Should().NotContain("hd");
            // required audit fields present on success
            if (log.Action == "GOOGLE_LOGIN_SUCCEEDED")
            {
                log.TraceId.Should().NotBeNull();
                log.MetadataJson.Should().Contain("\"newUser\"");
                log.MetadataJson.Should().Contain("\"existingUser\"");
                log.MetadataJson.Should().Contain("\"linkedByGoogleSubject\"");
                log.MetadataJson.Should().Contain("\"linkedByEmail\"");
                log.MetadataJson.Should().Contain("\"wasUnverified\"");
                log.MetadataJson.Should().Contain("\"passwordRemoved\"");
                log.MetadataJson.Should().Contain("\"sessionsRevoked\"");
                log.MetadataJson.Should().Contain("\"membershipPolicy\"");
            }
        }
    }

    [Fact]
    public async Task GoogleLogin_RawTokenAbsentFromLogs()
    {
        var provider = new CapturingLoggerProvider();
        var (factory, client, verifier) = await CreateHostAsync(services =>
        {
            services.RemoveAll<ILoggerFactory>();
            services.AddSingleton<ILoggerFactory>(new CapturingLoggerFactory(provider));
        });
        using var _ = factory; using var __ = client;

        var email = UniqueEmail("logs").ToLowerInvariant();
        const string secretToken = "eyJhbGciOiJSUzI1NiJ9.SECRETLOGVALUE.sigsecretvalue";
        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("secret-sub-xyz", email, true, "Log User"));

        (await GoogleAsync(client, secretToken)).StatusCode.Should().Be(HttpStatusCode.OK);
        verifier.Handler = (_, _) => throw new AuthException("GOOGLE_TOKEN_INVALID", "Invalid or expired Google sign-in token.");
        (await GoogleAsync(client, secretToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        provider.FindSecret(secretToken).Should().BeNull();
        provider.FindSecret("secret-sub-xyz").Should().BeNull();   // sub not logged
        var all = string.Join("\n", provider.Entries.SelectMany(e => e.AllText()));
        all.Should().NotContain("SECRETLOGVALUE");
        all.Should().NotContain("sigsecretvalue");
    }

    // ============================ NO CLAIM TRUST ============================

    [Fact]
    public async Task GoogleLogin_NoTenantRolePlatformAdminClaimsAccepted_OnlyIdTokenBound()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory; using var __ = client;

        var email = UniqueEmail("notrust");
        // request body contains ONLY idToken; extra fields in JSON are ignored by model binding.
        var json = JsonSerializer.Serialize(new
        {
            idToken = "h.p.s",
            tenant = "evil",
            organization = "evil",
            role = "PlatformAdmin",
            companyId = Guid.NewGuid(),
            PlatformAdmin = true,
            email = "attacker@evil.example",
            sub = "attacker",
        });
        var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

        // verifier returns OUR verified identity; the injected body fields are never read
        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("real-sub", email, true, "Real User"));
        var res = await client.PostAsync("/api/auth/google", content);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = (await res.Content.ReadFromJsonAsync<AuthResponse>())!;
        body.Email.Should().Be(email);   // not attacker@evil.example

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<UrbanovaIdentityUser>>();
        var identity = await users.FindByLoginAsync("Google", "real-sub");
        identity!.IsPlatformAdmin.Should().BeFalse();
        (await db.OrganizationMemberships.CountAsync(m => m.UserId == body.UserId)).Should().Be(0);
        var domain = await db.DomainUsers.AsNoTracking().SingleAsync(u => u.Id == body.UserId);
        domain.CompanyId.Should().BeNull();
        domain.Role.Should().BeNull();
    }

    // ============================ F-02: auth-login rate limit on POST /api/auth/google ============================

    [Fact]
    public async Task GoogleLogin_RateLimit_SameIp_LimitedByAuthLogin_FirstAllowedReachAuth_NoTokenLeak()
    {
        // own factory + own DB => isolated rate-limit state from other tests
        var provider = new CapturingLoggerProvider();
        var (factory, client, verifier) = await CreateHostAsync(services =>
        {
            services.RemoveAll<ILoggerFactory>();
            services.AddSingleton<ILoggerFactory>(new CapturingLoggerFactory(provider));
        });
        using var _ = factory; using var __ = client;

        const string secretToken = "eyJhbGciOiJSUzI1NiJ9.RATELIMIT-SECRET-VALUE.sigSECRETvalue";
        const int authLoginLimit = 10; // production auth-login permit limit (not changed for the test)
        var verifierCalls = 0;
        verifier.Handler = (_, _) =>
        {
            verifierCalls++;
            return Task.FromResult(new GoogleVerifiedIdentity("rate-sub", UniqueEmail("rl"), true, "Rate User"));
        };

        var responses = new List<HttpResponseMessage>();
        for (var i = 0; i < authLoginLimit + 1; i++)
            responses.Add(await GoogleAsync(client, secretToken));

        // first N allowed attempts reach authentication behavior (crypto verification)
        verifierCalls.Should().Be(authLoginLimit);
        // allowed attempts reach auth behavior; we don't require success here
        responses.Take(authLoginLimit).Should().OnlyContain(r => r.StatusCode != HttpStatusCode.TooManyRequests);
        // the request after the configured limit returns 429
        responses[^1].StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        // exactly the allowed attempts ran auth; the 429 attempt did not
        responses.Count(r => r.StatusCode == HttpStatusCode.TooManyRequests).Should().Be(1);

        // no raw ID token reflected in any response body...
        foreach (var r in responses)
            (await r.Content.ReadAsStringAsync()).Should().NotContain(secretToken);
        // ...or logged
        var allLogs = string.Join("\n", provider.Entries.SelectMany(e => e.AllText()));
        allLogs.Should().NotContain(secretToken);
        allLogs.Should().NotContain("RATELIMIT-SECRET-VALUE");
        allLogs.Should().NotContain("sigSECRETvalue");

        foreach (var r in responses) r.Dispose();
    }

    // ============================ F-03: concurrent account creation/linking ============================

    [Fact]
    public async Task GoogleLogin_ConcurrentSameEmailAndSubject_OneAccountOneDomainOneLink_NoDuplicates_Consistent()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory; using var __ = client;

        var email = UniqueEmail("gconc").ToLowerInvariant();
        const string sub = "concurrent-google-sub";
        // deterministic barrier: BOTH requests must reach verification before EITHER proceeds,
        // guaranteeing genuine concurrent account creation/linking (not serialized stubs).
        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrived = 0;
        verifier.Handler = async (_, _) =>
        {
            if (Interlocked.Increment(ref arrived) == 2) barrier.TrySetResult();
            await barrier.Task;
            return new GoogleVerifiedIdentity(sub, email, true, "Concurrent User");
        };

        // snapshot tenant/membership/role/PlatformAdmin before
        using var scope0 = factory.Services.CreateScope();
        var db0 = scope0.ServiceProvider.GetRequiredService<AppDbContext>();

        var c1 = factory.CreateClient();
        var c2 = factory.CreateClient();
        try
        {
            var t1 = GoogleAsync(c1, "h.p.1");
            var t2 = GoogleAsync(c2, "h.p.2");
            var results = await Task.WhenAll(t1, t2);

            // both resolve safely to the same account/session OR one fails with a STABLE conflict;
            // never a 401-for-internal / never a duplicate
            var ok = results.Where(r => r.StatusCode == HttpStatusCode.OK).ToArray();
            ok.Should().NotBeEmpty();
            results.Should().OnlyContain(r =>
                r.StatusCode == HttpStatusCode.OK || r.StatusCode == HttpStatusCode.InternalServerError || r.StatusCode == HttpStatusCode.Conflict);

            Guid? userIdFromOk = null;
            foreach (var r in ok)
            {
                var rawOk = await r.Content.ReadAsStringAsync();
                var body = JsonSerializer.Deserialize<AuthResponse>(rawOk, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                body.Should().NotBeNull();
                if (userIdFromOk is null) userIdFromOk = body!.UserId;
                body!.UserId.Should().Be(userIdFromOk.Value, "both requests resolve to the SAME account");
                rawOk.Should().NotContain("h.p.1").And.NotContain("h.p.2");
            }

            // a stable conflict, if any, is a known stable code with no internals
            foreach (var r in results.Where(r => r.StatusCode != HttpStatusCode.OK))
            {
                var raw = await r.Content.ReadAsStringAsync();
                raw.Should().NotContain("h.p.1").And.NotContain("h.p.2");
                using var doc = JsonDocument.Parse(raw);
                var code = doc.RootElement.TryGetProperty("code", out var c) ? c.GetString() : null;
                code.Should().BeOneOf("GOOGLE_LOGIN_FAILED", "GOOGLE_LOGIN_CONFLICT", "GOOGLE_ACCOUNT_MISMATCH");
            }

            // --- DATABASE CONSISTENT: exactly one Identity account, one Domain user, one Google link, no duplicates ---
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<UrbanovaIdentityUser>>();

            (await db.Users.CountAsync(u => u.NormalizedEmail == email.ToUpperInvariant())).Should().Be(1);
            (await db.DomainUsers.CountAsync(u => u.Email == email)).Should().Be(1);

            var links = await db.Set<Microsoft.AspNetCore.Identity.IdentityUserLogin<Guid>>().AsNoTracking().ToListAsync();
            var googleLinks = links.Where(l => l.LoginProvider == "Google").ToList();
            googleLinks.Count(l => l.ProviderKey == sub).Should().Be(1, "one Google provider link, no duplicate");
            googleLinks.Should().OnlyContain(l => l.ProviderKey == sub);

            var userId = userIdFromOk ?? (await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant())).Id;
            (await db.Users.CountAsync(u => u.Id == userId)).Should().Be(1);
            (await db.DomainUsers.CountAsync(u => u.Id == userId)).Should().Be(1);

            // tenant / membership / role / PlatformAdmin unchanged
            var identity = await users.FindByIdAsync(userId.ToString());
            identity!.IsPlatformAdmin.Should().BeFalse();
            (await db.OrganizationMemberships.CountAsync(m => m.UserId == userId)).Should().Be(0);
            var domain = await db.DomainUsers.AsNoTracking().SingleAsync(u => u.Id == userId);
            domain.CompanyId.Should().BeNull();
            domain.Role.Should().BeNull();
            domain.Status.Should().Be(AccountStatus.Active);

            // no Google login for any other user/sub
            (await db.Set<Microsoft.AspNetCore.Identity.IdentityUserLogin<Guid>>().CountAsync(l => l.LoginProvider == "Google" && l.ProviderKey == sub)).Should().Be(1);
        }
        finally
        {
            c1.Dispose(); c2.Dispose();
        }
    }

    // ============================ F-07: canonical audit metadata ============================

    private static async Task<JsonElement> LastGoogleAuditAsync(AppDbContext db, string action, Guid? actorId = null)
    {
        var query = db.AuditLogs.AsNoTracking().Where(a => a.Action == action);
        if (actorId is not null) query = query.Where(a => a.ActorId == actorId);
        var last = (await query.ToListAsync()).OrderByDescending(a => a.CreatedAt).First();
        using var doc = JsonDocument.Parse(last.MetadataJson ?? "{}");
        return doc.RootElement.Clone();
    }

    [Fact]
    public async Task GoogleAudit_NewUser_ExactCanonicalMetadata()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory; using var __ = client;
        var email = UniqueEmail("aud-new").ToLowerInvariant();
        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("aud-new-sub", email, true, "New User"));

        (await GoogleAsync(client)).StatusCode.Should().Be(HttpStatusCode.OK);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var m = await LastGoogleAuditAsync(db, "GOOGLE_LOGIN_SUCCEEDED");

        m.GetProperty("newUser").GetBoolean().Should().BeTrue();
        m.GetProperty("existingUser").GetBoolean().Should().BeFalse();
        m.GetProperty("linkedByGoogleSubject").GetBoolean().Should().BeTrue();
        m.GetProperty("linkedByEmail").GetBoolean().Should().BeFalse();
        m.GetProperty("wasUnverified").GetBoolean().Should().BeFalse();
        m.GetProperty("wasEmailConfirmed").GetBoolean().Should().BeTrue();
        m.GetProperty("wasPendingVerification").GetBoolean().Should().BeFalse();
        m.GetProperty("hadPassword").GetBoolean().Should().BeFalse();
        m.GetProperty("passwordRemoved").GetBoolean().Should().BeFalse();
        m.GetProperty("activeRefreshSessions").GetInt32().Should().Be(0);
        m.GetProperty("organizationMemberships").GetInt32().Should().Be(0);
        m.GetProperty("existingExternalLogins").GetInt32().Should().Be(0);
        m.GetProperty("sessionsRevoked").GetInt32().Should().Be(0);
        m.GetProperty("membershipPolicy").GetString().Should().Be("none");
        m.GetProperty("errorCode").ValueKind.Should().Be(JsonValueKind.Null);
        // no secrets/sub
        m.ToString().Should().NotContain("aud-new-sub").And.NotContain(email);
    }

    [Fact]
    public async Task GoogleAudit_ActiveVerifiedEmailLink_ExactCanonicalMetadata_SessionsPreserved()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory; using var __ = client;

        var email = UniqueEmail("aud-active").ToLowerInvariant();
        var reg = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, Password, "Active User"));
        var regBody = (await reg.Content.ReadFromJsonAsync<AuthResponse>())!;

        // active + verified
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Users.Where(u => u.Id == regBody.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailConfirmed, true));
            await db.DomainUsers.Where(u => u.Id == regBody.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, AccountStatus.Active));
        }

        // F-11 + F-07: an existing valid refresh session is PRESERVED on active-verified linking
        var beforeCount = 1; // legacy register created one session

        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("aud-active-sub", email, true, "Active User"));
        (await GoogleAsync(client)).StatusCode.Should().Be(HttpStatusCode.OK);

        using var check = factory.Services.CreateScope();
        var db2 = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var m = await LastGoogleAuditAsync(db2, "GOOGLE_LOGIN_SUCCEEDED", regBody.UserId);

        m.GetProperty("newUser").GetBoolean().Should().BeFalse();
        m.GetProperty("existingUser").GetBoolean().Should().BeTrue();
        m.GetProperty("linkedByGoogleSubject").GetBoolean().Should().BeFalse();
        m.GetProperty("linkedByEmail").GetBoolean().Should().BeTrue();
        m.GetProperty("wasUnverified").GetBoolean().Should().BeFalse();
        m.GetProperty("wasEmailConfirmed").GetBoolean().Should().BeTrue();
        m.GetProperty("wasPendingVerification").GetBoolean().Should().BeFalse();
        m.GetProperty("hadPassword").GetBoolean().Should().BeTrue();
        m.GetProperty("passwordRemoved").GetBoolean().Should().BeFalse();       // password preserved (F-09)
        m.GetProperty("activeRefreshSessions").GetInt32().Should().Be(beforeCount); // unrevoked+unexpired before transition
        m.GetProperty("sessionsRevoked").GetInt32().Should().Be(0);            // active-verified linking revokes nothing
        m.GetProperty("membershipPolicy").GetString().Should().Be("none");

        // F-11: existing valid refresh session still usable after active-verified linking
        var oldRefresh = regBody.RefreshToken;
        var refresh = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(oldRefresh));
        refresh.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GoogleAudit_PendingSafeTransition_ExactCanonicalMetadata()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory; using var __ = client;

        var email = UniqueEmail("aud-pend").ToLowerInvariant();
        // pending + unverified pre-registration, no membership/company, attacker password
        await factory.CreateClient().PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, AttackerPassword, "Attacker"));

        Guid userId;
        int activeSessionsBefore;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            userId = (await db.Users.SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant())).Id;
            await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s
                .SetProperty(u => u.EmailConfirmed, false)
                .SetProperty(u => u.RequiresEmailVerification, true)
                .SetProperty(u => u.Status, AccountStatus.PendingVerification));
            await db.DomainUsers.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, AccountStatus.PendingVerification));
            activeSessionsBefore = await db.RefreshTokens.CountAsync(r => r.UserId == userId && r.RevokedAt == null && r.ExpiresAt > DateTimeOffset.UtcNow);
        }

        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("aud-pend-sub", email, true, "Victim"));
        (await GoogleAsync(client)).StatusCode.Should().Be(HttpStatusCode.OK);

        using var check = factory.Services.CreateScope();
        var db2 = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var m = await LastGoogleAuditAsync(db2, "GOOGLE_LOGIN_SUCCEEDED", userId);

        m.GetProperty("wasUnverified").GetBoolean().Should().BeTrue();
        m.GetProperty("wasEmailConfirmed").GetBoolean().Should().BeFalse();
        m.GetProperty("wasPendingVerification").GetBoolean().Should().BeTrue(); // canonical pending expression
        m.GetProperty("hadPassword").GetBoolean().Should().BeTrue();
        m.GetProperty("passwordRemoved").GetBoolean().Should().BeTrue();
        m.GetProperty("activeRefreshSessions").GetInt32().Should().Be(activeSessionsBefore); // unrevoked+unexpired before transition
        m.GetProperty("sessionsRevoked").GetInt32().Should().Be(activeSessionsBefore);       // exactly those revoked; expired not counted
        m.GetProperty("membershipPolicy").GetString().Should().Be("no-untrusted-pending");
        m.GetProperty("organizationMemberships").GetInt32().Should().Be(0);
        // consistency: sessionsRevoked == activeRefreshSessions for pending transition
        m.GetProperty("sessionsRevoked").GetInt32().Should().Be(m.GetProperty("activeRefreshSessions").GetInt32());
    }

    [Fact]
    public async Task GoogleAudit_PendingMembershipFailClosed_ExactCanonicalMetadata_NothingRevoked()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory; using var __ = client;

        var email = UniqueEmail("aud-mem").ToLowerInvariant();
        var regRes = await factory.CreateClient().PostAsJsonAsync("/api/auth/register-with-company", new RegisterWithCompanyRequest(
            "Attacker", email, AttackerPassword, AttackerPassword, null, "Engineer", null,
            new CompanyRegistrationRequest($"Firm {Guid.NewGuid():N}", "Consulting Office", "11-50", "Urban Planning", "United Arab Emirates", "Dubai", null, null)));
        regRes.StatusCode.Should().Be(HttpStatusCode.Accepted);

        Guid userId;
        int membershipsBefore;
        int sessionsBefore;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            userId = (await db.Users.SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant())).Id;
            membershipsBefore = await db.OrganizationMemberships.CountAsync(m => m.UserId == userId);
            sessionsBefore = await db.RefreshTokens.CountAsync(r => r.UserId == userId && r.RevokedAt == null && r.ExpiresAt > DateTimeOffset.UtcNow);
        }

        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("aud-mem-sub", email, true, "Victim"));
        (await GoogleAsync(client)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var check = factory.Services.CreateScope();
        var db2 = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var m = await LastGoogleAuditAsync(db2, "GOOGLE_LOGIN_FAILED", userId);

        m.GetProperty("wasUnverified").GetBoolean().Should().BeTrue();
        m.GetProperty("wasEmailConfirmed").GetBoolean().Should().BeFalse();
        m.GetProperty("wasPendingVerification").GetBoolean().Should().BeTrue();
        m.GetProperty("hadPassword").GetBoolean().Should().BeTrue();
        m.GetProperty("activeRefreshSessions").GetInt32().Should().Be(sessionsBefore); // unrevoked+unexpired before transition
        m.GetProperty("organizationMemberships").GetInt32().Should().Be(membershipsBefore);
        m.GetProperty("sessionsRevoked").GetInt32().Should().Be(0);   // nothing revoked on fail-closed
        m.GetProperty("passwordRemoved").GetBoolean().Should().BeFalse();
        m.GetProperty("membershipPolicy").GetString().Should().Be("failed-closed-untrusted-pending");
        m.GetProperty("errorCode").GetString().Should().Be("GOOGLE_PENDING_ACCOUNT_REQUIRES_RECOVERY");

        // unchanged
        (await db2.OrganizationMemberships.CountAsync(m => m.UserId == userId)).Should().Be(membershipsBefore);
    }

    [Fact]
    public async Task GoogleAudit_SubjectMismatch_ExactCanonicalMetadata_NothingRevoked()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory; using var __ = client;

        var email = UniqueEmail("aud-mismatch").ToLowerInvariant();
        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("original-sub", email, true, "Owner"));
        (await GoogleAsync(client, "h.p.1")).StatusCode.Should().Be(HttpStatusCode.OK);

        Guid userId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            userId = (await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant())).Id;
        }

        // different Google subject for same already-linked email
        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity("different-sub", email, true, "Imposter"));
        (await GoogleAsync(client, "h.p.2")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var check = factory.Services.CreateScope();
        var db2 = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var m = await LastGoogleAuditAsync(db2, "GOOGLE_LOGIN_FAILED", userId);

        m.GetProperty("errorCode").GetString().Should().Be("GOOGLE_ACCOUNT_MISMATCH");
        m.GetProperty("existingUser").GetBoolean().Should().BeTrue();
        m.GetProperty("linkedByGoogleSubject").GetBoolean().Should().BeFalse();
        m.GetProperty("linkedByEmail").GetBoolean().Should().BeTrue();
        m.GetProperty("wasUnverified").GetBoolean().Should().BeFalse();
        m.GetProperty("wasEmailConfirmed").GetBoolean().Should().BeTrue();
        m.GetProperty("wasPendingVerification").GetBoolean().Should().BeFalse();
        m.GetProperty("hadPassword").GetBoolean().Should().BeFalse();
        m.GetProperty("activeRefreshSessions").GetInt32().Should().Be(1); // one unrevoked+unexpired session before transition
        m.GetProperty("organizationMemberships").GetInt32().Should().Be(0);
        m.GetProperty("existingExternalLogins").GetInt32().Should().Be(1); // existing Google link
        m.GetProperty("sessionsRevoked").GetInt32().Should().Be(0); // nothing revoked on subject mismatch
        m.GetProperty("passwordRemoved").GetBoolean().Should().BeFalse();
        m.GetProperty("membershipPolicy").GetString().Should().Be("none");
        // no Google sub audited
        m.ToString().Should().NotContain("original-sub").And.NotContain("different-sub");
    }

    // ============================ F-08: internal error mapping ============================

    [Fact]
    public async Task GoogleLogin_InvariantFailure_Stable500NotUnauthorized_NoInternals()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory; using var __ = client;

        // invalid credential -> 401 GOOGLE_TOKEN_INVALID
        verifier.Handler = (_, _) => throw new AuthException("GOOGLE_TOKEN_INVALID", "Invalid or expired Google sign-in token.");
        var cred = await GoogleAsync(client, "h.p.bad");
        cred.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await cred.Content.ReadAsStringAsync()).Should().Contain("GOOGLE_TOKEN_INVALID");

        // genuine internal/invariant failure from verification -> stable 500, NOT 401, no internals
        const string internalDetail = "sensitive-internal-db-detail-XYZ";
        verifier.Handler = (_, _) => throw new InvalidOperationException(internalDetail);
        var internalRes = await GoogleAsync(client, "h.p.boom");
        internalRes.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var raw = await internalRes.Content.ReadAsStringAsync();
        raw.Should().Contain("GOOGLE_LOGIN_FAILED");
        raw.Should().NotContain(internalDetail);
        raw.Should().NotContain("InvalidOperationException");

        // not configured -> 503 remains
        verifier.Handler = (_, _) => throw new AuthException("GOOGLE_AUTH_NOT_CONFIGURED", "Sign in with Google is not configured.");
        var notConfigured = await GoogleAsync(client, "h.p.cfg");
        notConfigured.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    // ============================ F-10: already-linked later unverified with membership -> fail closed ============================

    [Fact]
    public async Task GoogleLogin_AlreadyLinkedAccount_LaterUnverifiedWithMembership_FailsClosed_NoRecovery()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory; using var __ = client;

        var email = UniqueEmail("f10").ToLowerInvariant();
        const string sub = "f10-linked-sub";
        verifier.Handler = (_, _) => Task.FromResult(new GoogleVerifiedIdentity(sub, email, true, "F10 User"));

        // 1) Google-link an active verified account
        (await GoogleAsync(client, "h.p.1")).StatusCode.Should().Be(HttpStatusCode.OK);
        Guid userId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            userId = (await db.Users.SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant())).Id;
            // 2) LATER becomes unverified WHILE holding membership/company state
            await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s
                .SetProperty(u => u.EmailConfirmed, false).SetProperty(u => u.RequiresEmailVerification, true).SetProperty(u => u.Status, AccountStatus.PendingVerification));
            await db.DomainUsers.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, AccountStatus.PendingVerification));
            var company = Guid.NewGuid();
            db.Companies.Add(new Company { Id = company, Name = "F10 Co", CreatedBy = userId });
            db.OrganizationMemberships.Add(new OrganizationMembership { CompanyId = company, UserId = userId, Role = OrganizationRole.Owner, CreatedBy = userId });
            await db.SaveChangesAsync();
        }

        // 3) same already-linked Google sub -> FAIL CLOSED, no automatic recovery
        var res = await GoogleAsync(client, "h.p.2");
        res.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await res.Content.ReadAsStringAsync()).Should().Contain("GOOGLE_PENDING_ACCOUNT_REQUIRES_RECOVERY");

        using var check = factory.Services.CreateScope();
        var db2 = check.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db2.Users.AsNoTracking().SingleAsync(u => u.Id == userId)).EmailConfirmed.Should().BeFalse();
        (await db2.OrganizationMemberships.CountAsync(m => m.UserId == userId)).Should().Be(1); // untouched
        // still exactly one Google link; no duplicate created
        (await db2.Set<Microsoft.AspNetCore.Identity.IdentityUserLogin<Guid>>().CountAsync(l => l.LoginProvider == "Google" && l.ProviderKey == sub)).Should().Be(1);
    }

    // F-03 (concurrent linking): two concurrent Google logins linking the SAME sub to an existing verified account
    [Fact]
    public async Task GoogleLogin_ConcurrentSameEmailAndSubject_LinkingExistingAccount_OneLink_NoDuplicates_Unchanged()
    {
        var (factory, client, verifier) = await CreateHostAsync();
        using var _ = factory; using var __ = client;

        var email = UniqueEmail("glink").ToLowerInvariant();
        const string sub = "concurrent-link-sub";

        // pre-existing ACTIVE + VERIFIED account, NOT yet Google-linked, with tenant/membership/role/admin
        var reg = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, Password, "Link User"));
        var regBody = (await reg.Content.ReadFromJsonAsync<AuthResponse>())!;

        var companyId = Guid.NewGuid();
        const string originalRole = "Architect";
        bool originalAdmin; int membershipsBefore; string? originalDomainRole;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Users.Where(u => u.Id == regBody.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailConfirmed, true).SetProperty(u => u.IsPlatformAdmin, true));
            await db.DomainUsers.Where(u => u.Id == regBody.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, AccountStatus.Active));
            db.Companies.Add(new Company { Id = companyId, Name = "Acme", CreatedBy = regBody.UserId });
            db.OrganizationMemberships.Add(new OrganizationMembership { CompanyId = companyId, UserId = regBody.UserId, Role = OrganizationRole.Owner, CreatedBy = regBody.UserId });
            await db.SaveChangesAsync();
            await db.DomainUsers.Where(u => u.Id == regBody.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.CompanyId, companyId).SetProperty(u => u.Role, originalRole));

            var identity = await db.Users.AsNoTracking().SingleAsync(u => u.Id == regBody.UserId);
            originalAdmin = identity.IsPlatformAdmin;
            membershipsBefore = await db.OrganizationMemberships.CountAsync(m => m.UserId == regBody.UserId);
            originalDomainRole = originalRole;
        }

        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrived = 0;
        verifier.Handler = async (_, _) =>
        {
            if (Interlocked.Increment(ref arrived) == 2) barrier.TrySetResult();
            await barrier.Task;
            return new GoogleVerifiedIdentity(sub, email, true, "Link User");
        };

        var c1 = factory.CreateClient(); var c2 = factory.CreateClient();
        try
        {
            var results = await Task.WhenAll(GoogleAsync(c1, "h.p.1"), GoogleAsync(c2, "h.p.2"));

            var ok = results.Where(r => r.StatusCode == HttpStatusCode.OK).ToArray();
            ok.Should().NotBeEmpty();
            results.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.OK || r.StatusCode == HttpStatusCode.InternalServerError || r.StatusCode == HttpStatusCode.Conflict);
            foreach (var r in ok)
                (await r.Content.ReadFromJsonAsync<AuthResponse>())!.UserId.Should().Be(regBody.UserId, "same account");

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            // one account, one domain, ONE Google provider link, no duplicate
            (await db.Users.CountAsync(u => u.Id == regBody.UserId)).Should().Be(1);
            (await db.Users.CountAsync(u => u.NormalizedEmail == email.ToUpperInvariant())).Should().Be(1);
            (await db.DomainUsers.CountAsync(u => u.Id == regBody.UserId)).Should().Be(1);
            var links = await db.Set<Microsoft.AspNetCore.Identity.IdentityUserLogin<Guid>>().AsNoTracking().Where(l => l.LoginProvider == "Google").ToListAsync();
            links.Count(l => l.ProviderKey == sub).Should().Be(1);
            links.Should().OnlyContain(l => l.ProviderKey == sub);

            // tenant / membership / role / PlatformAdmin unchanged
            var identity = await db.Users.AsNoTracking().SingleAsync(u => u.Id == regBody.UserId);
            identity.IsPlatformAdmin.Should().Be(originalAdmin);
            (await db.OrganizationMemberships.CountAsync(m => m.UserId == regBody.UserId)).Should().Be(membershipsBefore);
            var membership = await db.OrganizationMemberships.AsNoTracking().SingleAsync(m => m.UserId == regBody.UserId);
            membership.Role.Should().Be(OrganizationRole.Owner);
            membership.CompanyId.Should().Be(companyId);
            var domain = await db.DomainUsers.AsNoTracking().SingleAsync(u => u.Id == regBody.UserId);
            domain.CompanyId.Should().Be(companyId);
            domain.Role.Should().Be(originalDomainRole);
            domain.Status.Should().Be(AccountStatus.Active);
        }
        finally { c1.Dispose(); c2.Dispose(); }
    }
}
