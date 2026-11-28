using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Application.Auth;

namespace Urbanova.IntegrationTests;

/// <summary>
/// PR3 password recovery over HTTP: neutral forgot issuance, cooldown/rolling-hour suppression,
/// single-use hashed reset tokens, Identity-compatible password updates, atomic refresh-token
/// revocation, account-state preservation, and concurrency-safe final states.
/// </summary>
public sealed class PasswordResetTests : PasswordResetTestBase
{
    [Fact]
    public async Task Forgot_KnownAccount_IssuesOneHashedTokenAndEmail_UnknownIsIdenticalAndSilent()
    {
        var email = UniqueEmail("forgot-known");
        await RegisterLegacyAndReadAsync(email);

        var rawToken = await ForgotAndCaptureTokenAsync(email);
        var message = Email.Snapshot().Single(m => m.To == email && IsResetMail(m));
        message.Subject.Should().Be(ResetMailSubject);
        message.Body.Should().Contain($"#token={rawToken}")
            .And.Contain("30 minutes")
            .And.Contain("used once")
            .And.Contain("ignore")
            .And.NotContain(OldPassword)
            .And.NotContain("?token=");

        await using var db = NewDbContext();
        var identity = await db.Users.AsNoTracking().SingleAsync(u => u.Email == email);
        var row = await db.PasswordResetTokens.AsNoTracking().SingleAsync(t => t.UserId == identity.Id);
        row.TokenHash.Should().MatchRegex("^[0-9a-f]{64}$");
        row.TokenHash.Should().Be(TokenService.HashPasswordResetToken(rawToken));
        row.TokenHash.Should().NotBe(rawToken);
        row.ConsumedAt.Should().BeNull();
        row.InvalidatedAt.Should().BeNull();
        row.ExpiresAt.Should().BeCloseTo(DateTimeOffset.UtcNow.AddMinutes(30), TimeSpan.FromMinutes(2));

        var unknown = UniqueEmail("forgot-unknown");
        var mailsBefore = Email.Snapshot().Count(m => m.To == unknown && IsResetMail(m));
        using var neutral = await ForgotAsync(unknown);
        await AssertNeutralForgotAsync(neutral);
        await Email.AssertNoMessageArrivesAsync(
            m => m.To == unknown && IsResetMail(m), mailsBefore);
    }

    [Fact]
    public async Task Forgot_NeutralBody_IsByteIdenticalAcrossStates_AndCooldownSuppression()
    {
        var verified = UniqueEmail("forgot-parity-verified");
        await RegisterLegacyAndReadAsync(verified);

        var pending = UniqueEmail("forgot-parity-pending");
        using (var registered = await Client.PostAsJsonAsync(
                   "/api/auth/register-with-company", NewRequest(pending)))
        {
            registered.StatusCode.Should().Be(HttpStatusCode.Accepted);
        }

        var locked = UniqueEmail("forgot-parity-locked");
        await RegisterLegacyAndReadAsync(locked);
        HttpStatusCode? lockedStatus = null;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var failed = await LoginWithAsync(locked, "Wrong!Pass1");
            lockedStatus = failed.StatusCode;
        }
        lockedStatus.Should().Be(HttpStatusCode.Locked);

        var unknown = UniqueEmail("forgot-parity-unknown");
        var bodies = new List<string>();
        foreach (var address in new[] { verified, pending, locked, unknown })
        {
            using var response = await ForgotAsync(address);
            response.StatusCode.Should().Be(HttpStatusCode.Accepted);
            bodies.Add(await response.Content.ReadAsStringAsync());
        }

        // The verified account's first request is still inside its 60-second cooldown.
        using (var suppressed = await ForgotAsync(verified))
        {
            suppressed.StatusCode.Should().Be(HttpStatusCode.Accepted);
            bodies.Add(await suppressed.Content.ReadAsStringAsync());
        }

        bodies.Distinct(StringComparer.Ordinal).Should().ContainSingle(
            "verified, pending, locked, unknown and cooldown-suppressed requests share one exact body");
        await Email.AssertNoMessageArrivesAsync(
            message => message.To == unknown && IsResetMail(message), 0);
    }

    [Fact]
    public async Task Forgot_Cooldown_SuppressesSecondRequestWithoutWriteOrEmail()
    {
        var email = UniqueEmail("forgot-cooldown");
        await RegisterLegacyAndReadAsync(email);
        await ForgotAndCaptureTokenAsync(email);

        using var suppressed = await ForgotAsync(email);
        await AssertNeutralForgotAsync(suppressed);
        await Email.AssertNoMessageArrivesAsync(m => m.To == email && IsResetMail(m), 1);

        await using var db = NewDbContext();
        var identity = await db.Users.AsNoTracking().SingleAsync(u => u.Email == email);
        (await db.PasswordResetTokens.CountAsync(t => t.UserId == identity.Id)).Should().Be(1);
        (await db.PasswordResetTokens.CountAsync(t =>
            t.UserId == identity.Id && t.ConsumedAt == null && t.InvalidatedAt == null)).Should().Be(1);
    }

    [Fact]
    public async Task Forgot_RollingHourLimit_SuppressesSixthIssuance()
    {
        var email = UniqueEmail("forgot-hourly");
        await RegisterLegacyAndReadAsync(email);
        await using var identityDb = NewDbContext();
        var identity = await identityDb.Users.AsNoTracking().SingleAsync(u => u.Email == email);

        await SeedInvalidatedIssuancesAsync(identity.Id, 5, TimeSpan.FromMinutes(10));
        var mailsBefore = Email.Snapshot().Count(m => m.To == email && IsResetMail(m));

        using var suppressed = await ForgotAsync(email);
        await AssertNeutralForgotAsync(suppressed);
        await Email.AssertNoMessageArrivesAsync(
            m => m.To == email && IsResetMail(m), mailsBefore);

        await using var db = NewDbContext();
        (await db.PasswordResetTokens.CountAsync(t => t.UserId == identity.Id)).Should().Be(5);
    }

    [Fact]
    public async Task Forgot_NewIssuance_InvalidatesPrevious_AndOnlyNewTokenResets()
    {
        var email = UniqueEmail("forgot-invalidate");
        await RegisterLegacyAndReadAsync(email);
        var first = await ForgotAndCaptureTokenAsync(email);
        var identity = await IdentityAsync(email);
        await AgeLatestResetTokenAsync(identity.Id, TimeSpan.FromSeconds(61));

        var second = await ForgotAndCaptureTokenAsync(email);

        await using (var db = NewDbContext())
        {
            var rows = await db.PasswordResetTokens.AsNoTracking()
                .Where(t => t.UserId == identity.Id)
                .OrderBy(t => t.CreatedAt)
                .ToListAsync();
            rows.Should().HaveCount(2);
            rows[0].InvalidatedAt.Should().NotBeNull("the previous open token is retired");
            rows[1].ConsumedAt.Should().BeNull();
            rows[1].InvalidatedAt.Should().BeNull();
            (await db.PasswordResetTokens.CountAsync(t =>
                t.UserId == identity.Id && t.ConsumedAt == null && t.InvalidatedAt == null))
                .Should().Be(1);
        }

        using var oldAttempt = await ResetAsync(first);
        await AssertResetInvalidAsync(oldAttempt);

        using var freshAttempt = await ResetAsync(second);
        freshAttempt.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Forgot_ParallelFirstRequests_CreateOneRowOneEmailAndOneActiveToken()
    {
        var email = UniqueEmail("forgot-parallel-first");
        await RegisterLegacyAndReadAsync(email);

        var responses = await Task.WhenAll(ForgotAsync(email), ForgotAsync(email));
        foreach (var response in responses)
        {
            using (response)
                await AssertNeutralForgotAsync(response);
        }
        (await Email.WaitForMessageCountAsync(m => m.To == email && IsResetMail(m), 1))
            .Should().HaveCount(1);
        await Email.AssertNoMessageArrivesAsync(m => m.To == email && IsResetMail(m), 1);

        await using var db = NewDbContext();
        var identity = await db.Users.AsNoTracking().SingleAsync(u => u.Email == email);
        (await db.PasswordResetTokens.CountAsync(t => t.UserId == identity.Id)).Should().Be(1);
        (await db.PasswordResetTokens.CountAsync(t =>
            t.UserId == identity.Id && t.ConsumedAt == null && t.InvalidatedAt == null)).Should().Be(1);
    }

    [Fact]
    public async Task Forgot_ParallelRequestsWithAnAgedOpenToken_CreateExactlyOneReplacement()
    {
        var email = UniqueEmail("forgot-parallel-active");
        await RegisterLegacyAndReadAsync(email);
        await ForgotAndCaptureTokenAsync(email);
        var identity = await IdentityAsync(email);
        await AgeLatestResetTokenAsync(identity.Id, TimeSpan.FromSeconds(61));

        var responses = await Task.WhenAll(ForgotAsync(email), ForgotAsync(email));
        foreach (var response in responses)
        {
            using (response)
                await AssertNeutralForgotAsync(response);
        }
        (await Email.WaitForMessageCountAsync(m => m.To == email && IsResetMail(m), 2))
            .Should().HaveCount(2);
        await Email.AssertNoMessageArrivesAsync(m => m.To == email && IsResetMail(m), 2);

        await using var db = NewDbContext();
        (await db.PasswordResetTokens.CountAsync(t => t.UserId == identity.Id)).Should().Be(2,
            "only one of the two parallel requests may issue a replacement");
        (await db.PasswordResetTokens.CountAsync(t =>
            t.UserId == identity.Id && t.ConsumedAt == null && t.InvalidatedAt == null)).Should().Be(1);
    }

    [Fact]
    public async Task Reset_ValidToken_IsSingleUse_RevokesAllRefreshTokens_AndIssuesNoSession()
    {
        var email = UniqueEmail("reset-success");
        var registration = await RegisterLegacyAndReadAsync(email);
        using var loginResponse = await LoginWithAsync(email, OldPassword);
        loginResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var login = (await loginResponse.Content.ReadFromJsonAsync<AuthResponse>())!;

        var otherEmail = UniqueEmail("reset-other-user");
        var other = await RegisterLegacyAndReadAsync(otherEmail);

        var token = await ForgotAndCaptureTokenAsync(email);
        var before = await IdentityAsync(email);

        using var reset = await ResetAsync(token);
        reset.StatusCode.Should().Be(HttpStatusCode.OK);
        reset.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        var resetBody = await reset.Content.ReadAsStringAsync();
        resetBody.Should().NotContain(token).And.NotContain(NewPassword);
        using (var doc = JsonDocument.Parse(resetBody))
        {
            doc.RootElement.GetProperty("message").GetString().Should().Be(ResetSuccessMessage);
            doc.RootElement.TryGetProperty("accessToken", out _).Should().BeFalse();
            doc.RootElement.TryGetProperty("refreshToken", out _).Should().BeFalse();
        }

        var after = await IdentityAsync(email);
        after.PasswordHash.Should().NotBe(before.PasswordHash);
        after.SecurityStamp.Should().NotBe(before.SecurityStamp,
            "Identity's password update rotates the SecurityStamp");
        after.EmailConfirmed.Should().Be(before.EmailConfirmed);
        after.RequiresEmailVerification.Should().Be(before.RequiresEmailVerification);

        await using (var db = NewDbContext())
        {
            var identity = await db.Users.AsNoTracking().SingleAsync(u => u.Email == email);
            var stored = await db.PasswordResetTokens.AsNoTracking().SingleAsync(t => t.UserId == identity.Id);
            stored.ConsumedAt.Should().NotBeNull();
            stored.TokenHash.Should().Be(TokenService.HashPasswordResetToken(token));
            stored.TokenHash.Should().NotBe(token);
            (await db.RefreshTokens.CountAsync(r =>
                r.UserId == identity.Id && r.RevokedAt == null && r.ExpiresAt > DateTimeOffset.UtcNow))
                .Should().Be(0, "all active refresh tokens are revoked in the reset transaction");
        }

        using var oldRefresh1 = await RefreshAsync(registration.RefreshToken);
        oldRefresh1.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var oldRefresh2 = await RefreshAsync(login.RefreshToken);
        oldRefresh2.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var oldPassword = await LoginWithAsync(email, OldPassword);
        oldPassword.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var newPassword = await LoginWithAsync(email, NewPassword);
        newPassword.StatusCode.Should().Be(HttpStatusCode.OK);
        var newSession = (await newPassword.Content.ReadFromJsonAsync<AuthResponse>())!;
        using (var freshRefresh = await RefreshAsync(newSession.RefreshToken))
        {
            freshRefresh.StatusCode.Should().Be(HttpStatusCode.OK,
                "a fresh login after reset issues a normally usable refresh token");
        }

        using var otherRefresh = await RefreshAsync(other.RefreshToken);
        otherRefresh.StatusCode.Should().Be(HttpStatusCode.OK,
            "another account's refresh tokens are not part of this reset");

        // Documented residual: existing access JWTs are not SecurityStamp/version-checked yet.
        using var me = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        me.Headers.Authorization = new AuthenticationHeaderValue("Bearer", registration.AccessToken);
        (await Client.SendAsync(me)).StatusCode.Should().Be(HttpStatusCode.Unauthorized, "password reset terminates previous sessions and their access tokens");

        using var replay = await ResetAsync(token);
        await AssertResetInvalidAsync(replay);
    }

    [Fact]
    public async Task Reset_AllTokenAndConcurrencyFailures_ShareTheGenericProblem()
    {
        var email = UniqueEmail("reset-invalid-all");
        await RegisterLegacyAndReadAsync(email);
        var identity = await IdentityAsync(email);
        var now = DateTimeOffset.UtcNow;

        using var unknown = await ResetAsync(new string('A', 43));
        await AssertResetInvalidAsync(unknown);

        var (expired, expiredId) = await AddResetTokenAsync(
            identity.Id, expiresAt: now.AddMinutes(-1));
        using (var expiredResponse = await ResetAsync(expired))
            await AssertResetInvalidAsync(expiredResponse);

        await using (var db = NewDbContext())
        {
            await db.PasswordResetTokens
                .Where(t => t.Id == expiredId)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.InvalidatedAt, now));
        }

        var (superseded, supersededId) = await AddResetTokenAsync(identity.Id);
        await using (var db = NewDbContext())
        {
            await db.PasswordResetTokens
                .Where(t => t.Id == supersededId)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.InvalidatedAt, now));
        }
        var (_, newerId) = await AddResetTokenAsync(identity.Id);
        using (var supersededResponse = await ResetAsync(superseded))
            await AssertResetInvalidAsync(supersededResponse);
        await using (var db = NewDbContext())
        {
            await db.PasswordResetTokens
                .Where(t => t.Id == newerId)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.InvalidatedAt, now));
        }

        var (consumed, _) = await AddResetTokenAsync(identity.Id);
        using (var firstUse = await ResetAsync(consumed))
            firstUse.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var replay = await ResetAsync(consumed))
            await AssertResetInvalidAsync(replay);

        var (invalidatedUserToken, _) = await AddResetTokenAsync(
            identity.Id, invalidatedAt: now.AddMinutes(-1));
        using (var invalidatedResponse = await ResetAsync(invalidatedUserToken))
            await AssertResetInvalidAsync(invalidatedResponse);
    }

    [Fact]
    public async Task Reset_PasswordPolicyRunsBeforeTokenLookup_AndNeverConsumesTheToken()
    {
        var email = UniqueEmail("reset-policy");
        await RegisterLegacyAndReadAsync(email);
        var token = await ForgotAndCaptureTokenAsync(email);

        using var knownWeak = await ResetAsync(token, "password123");
        using var unknownWeak = await ResetAsync(new string('B', 43), "password123");

        foreach (var response in new[] { knownWeak, unknownWeak })
        {
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            doc.RootElement.GetProperty("code").GetString().Should().Be("VALIDATION_FAILED");
            doc.RootElement.GetProperty("title").GetString().Should().Be("VALIDATION_FAILED");
        }

        (await knownWeak.Content.ReadAsStringAsync())
            .Should().NotContain("password123").And.NotContain(token);
        (await unknownWeak.Content.ReadAsStringAsync())
            .Should().NotContain("password123").And.NotContain(token);

        var knownErrors = await ReadValidationErrorsAsync(knownWeak);
        var unknownErrors = await ReadValidationErrorsAsync(unknownWeak);
        knownErrors.Should().NotBeEmpty().And.Equal(unknownErrors,
            "password policy must be independent of token existence");

        using var mismatch = await ResetAsync(token, NewPassword, "Different!Pass2");
        mismatch.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        mismatch.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        (await ReadValidationErrorsAsync(mismatch, "ConfirmPassword")).Should().NotBeEmpty();

        await using (var db = NewDbContext())
        {
            var identity = await db.Users.AsNoTracking().SingleAsync(u => u.Email == email);
            (await db.PasswordResetTokens.CountAsync(t =>
                t.UserId == identity.Id && t.ConsumedAt == null && t.InvalidatedAt == null))
                .Should().Be(1, "policy failures happen before token lookup/consumption");
        }

        using var valid = await ResetAsync(token);
        valid.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Reset_PendingAccount_PreservesVerificationCompanyProfileAndRoles()
    {
        var email = UniqueEmail("reset-pending");
        var request = NewRequest(email) with
        {
            PhoneNumber = "+971500000000",
            LinkedIn = "https://www.linkedin.com/in/ana-silva",
        };
        using (var registered = await Client.PostAsJsonAsync("/api/auth/register-with-company", request))
            registered.StatusCode.Should().Be(HttpStatusCode.Accepted);
        await Email.WaitForMessageAsync(m => m.To == email);

        Guid userId;
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<Urbanova.Infrastructure.Persistence.UrbanovaIdentityUser>>();
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
            (await roles.CreateAsync(new IdentityRole<Guid>("ProjectManager"))).Succeeded.Should().BeTrue();
            var user = await users.FindByEmailAsync(email);
            (await users.AddToRoleAsync(user!, "ProjectManager")).Succeeded.Should().BeTrue();
            userId = user!.Id;
        }

        var token = await ForgotAndCaptureTokenAsync(email);
        var before = await IdentityAsync(email);
        var domainBefore = await ReadDomainProfileAsync(userId);
        var rolesBefore = await ReadRolesAsync(userId);

        using var reset = await ResetAsync(token);
        reset.StatusCode.Should().Be(HttpStatusCode.OK);

        var after = await IdentityAsync(email);
        after.RequiresEmailVerification.Should().BeTrue("reset never verifies the account");
        after.EmailConfirmed.Should().BeFalse();
        after.LockoutEnabled.Should().Be(before.LockoutEnabled);
        after.LockoutEnd.Should().Be(before.LockoutEnd);
        after.AccessFailedCount.Should().Be(before.AccessFailedCount);
        after.PhoneNumber.Should().Be(before.PhoneNumber);
        after.Email.Should().Be(before.Email);
        after.SecurityStamp.Should().NotBe(before.SecurityStamp);

        (await ReadDomainProfileAsync(userId)).Should().Be(domainBefore);
        (await ReadRolesAsync(userId)).Should().Equal(rolesBefore);

        using var pendingLogin = await LoginWithAsync(email, NewPassword);
        pendingLogin.StatusCode.Should().Be(HttpStatusCode.Unauthorized,
            "pending email verification still gates sign-in after a reset");
    }

    [Fact]
    public async Task Reset_LockedAccount_SucceedsButLockoutRemainsUnchanged()
    {
        var email = UniqueEmail("reset-locked");
        await RegisterLegacyAndReadAsync(email);

        HttpStatusCode? last = null;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var failed = await LoginWithAsync(email, "Wrong!Pass1");
            last = failed.StatusCode;
        }
        last.Should().Be(HttpStatusCode.Locked);

        var before = await IdentityAsync(email);
        before.LockoutEnd.Should().NotBeNull();
        var token = await ForgotAndCaptureTokenAsync(email);
        using var reset = await ResetAsync(token);
        reset.StatusCode.Should().Be(HttpStatusCode.OK);

        var after = await IdentityAsync(email);
        after.LockoutEnd.Should().Be(before.LockoutEnd);
        after.AccessFailedCount.Should().Be(before.AccessFailedCount);
        after.LockoutEnabled.Should().Be(before.LockoutEnabled);
        after.RequiresEmailVerification.Should().Be(before.RequiresEmailVerification);
        after.EmailConfirmed.Should().Be(before.EmailConfirmed);

        using var lockedLogin = await LoginWithAsync(email, NewPassword);
        lockedLogin.StatusCode.Should().Be(HttpStatusCode.Locked);
    }

    [Fact]
    public async Task Reset_ParallelSubmissions_YieldExactlyOneSuccessAndNoServerErrors()
    {
        var email = UniqueEmail("reset-parallel");
        await RegisterLegacyAndReadAsync(email);
        var token = await ForgotAndCaptureTokenAsync(email);

        var responses = await Task.WhenAll(
            ResetAsync(token), ResetAsync(token), ResetAsync(token), ResetAsync(token));
        try
        {
            responses.Count(response => response.StatusCode == HttpStatusCode.OK).Should().Be(1);
            var failures = responses
                .Where(response => response.StatusCode == HttpStatusCode.BadRequest)
                .ToArray();
            failures.Should().HaveCount(3);
            foreach (var failure in failures)
                await AssertResetInvalidAsync(failure);
            responses.Should().NotContain(response => (int)response.StatusCode >= 500);
        }
        finally
        {
            foreach (var response in responses)
                response.Dispose();
        }

        using var login = await LoginWithAsync(email, NewPassword);
        login.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Reset_TokenJustBeforeExpiry_Succeeds()
    {
        var email = UniqueEmail("reset-near-expiry");
        await RegisterLegacyAndReadAsync(email);
        var identity = await IdentityAsync(email);

        // No production clock abstraction exists; 10 seconds is the nearest reliable
        // active-side window without changing runtime code.
        var (token, _) = await AddResetTokenAsync(
            identity.Id, expiresAt: DateTimeOffset.UtcNow.AddSeconds(10));

        using var response = await ResetAsync(token);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync())
            .Should().NotContain(token).And.NotContain(NewPassword);
    }

    [Fact]
    public async Task Reset_TokenAtExpiryBoundary_IsGeneric()
    {
        var email = UniqueEmail("reset-at-expiry");
        await RegisterLegacyAndReadAsync(email);
        var identity = await IdentityAsync(email);

        // The service reads its own DateTimeOffset.UtcNow, so exact clock equality is not
        // representable from a test. A token stamped "now" is expired by the time the
        // request observes it; this covers the at/immediately-past side of the boundary.
        var (token, _) = await AddResetTokenAsync(
            identity.Id, expiresAt: DateTimeOffset.UtcNow);

        using var response = await ResetAsync(token);
        await AssertResetInvalidAsync(response);
    }

    [Fact]
    public async Task Reset_Success_LeavesNoOtherOpenTokenForTheUser()
    {
        var email = UniqueEmail("reset-siblings");
        await RegisterLegacyAndReadAsync(email);
        var token = await ForgotAndCaptureTokenAsync(email);
        var identity = await IdentityAsync(email);
        var (_, siblingId) = await AddResetTokenAsync(
            identity.Id, invalidatedAt: DateTimeOffset.UtcNow.AddMinutes(-1));

        using var response = await ResetAsync(token);
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        await using var db = NewDbContext();
        var rows = await db.PasswordResetTokens.AsNoTracking()
            .Where(t => t.UserId == identity.Id)
            .ToListAsync();

        // The filtered unique index permits at most one open token per user, so a genuine
        // second open sibling cannot be represented without changing the schema. This
        // asserts the strongest reachable postcondition: the reset is the only usable
        // token and no other open token survives.
        rows.Should().HaveCount(2);
        rows.Single(t => t.TokenHash == TokenService.HashPasswordResetToken(token))
            .ConsumedAt.Should().NotBeNull();
        rows.Single(t => t.Id == siblingId).InvalidatedAt.Should().NotBeNull();
        rows.Count(t => t.ConsumedAt is null && t.InvalidatedAt is null).Should().Be(0);
    }

    [Fact]
    public async Task Forgot_RacingUserDeletion_IsNeutralAndLeavesOnlyAnUnusableOrphan()
    {
        var email = UniqueEmail("forgot-delete-race");
        await RegisterLegacyAndReadAsync(email);
        var identity = await IdentityAsync(email);
        var mailsBefore = Email.Snapshot().Count(m => m.To == email && IsResetMail(m));

        var forgotTask = ForgotAsync(email);
        var deleteTask = DeleteIdentityAsync(identity.Id);
        await Task.WhenAll(forgotTask, deleteTask);

        using var forgot = await forgotTask;
        await AssertNeutralForgotAsync(forgot);
        (await forgot.Content.ReadAsStringAsync())
            .Should().NotContain(OldPassword).And.NotContain(NewPassword);

        List<Urbanova.Domain.Entities.PasswordResetToken> rows;
        await using (var db = NewDbContext())
        {
            (await db.Users.AsNoTracking().AnyAsync(u => u.Id == identity.Id))
                .Should().BeFalse("the deletion side of the race always wins eventually");
            rows = await db.PasswordResetTokens.AsNoTracking()
                .Where(t => t.UserId == identity.Id)
                .ToListAsync();
        }

        rows.Should().HaveCountLessThanOrEqualTo(1);
        rows.Count(t => t.ConsumedAt is null && t.InvalidatedAt is null)
            .Should().BeLessThanOrEqualTo(1, "a forgot that won the lock may leave one orphan");

        if (rows.Count == 0)
        {
            await Email.AssertNoMessageArrivesAsync(
                m => m.To == email && IsResetMail(m), mailsBefore);
            return;
        }

        var message = await Email.WaitForMessageAsync(m => m.To == email && IsResetMail(m));
        var token = TestEmailSink.ExtractPasswordResetToken(message);
        using var reset = await ResetAsync(token);
        await AssertResetInvalidAsync(reset);
    }

    [Fact]
    public async Task Reset_TokenForDeletedAccount_IsGeneric()
    {
        var email = UniqueEmail("reset-deleted");
        await RegisterLegacyAndReadAsync(email);
        var identity = await IdentityAsync(email);
        var (token, _) = await AddResetTokenAsync(identity.Id);

        await using (var db = NewDbContext())
        {
            await db.DomainUsers.Where(u => u.Id == identity.Id).ExecuteDeleteAsync();
            await db.Users.Where(u => u.Id == identity.Id).ExecuteDeleteAsync();
        }

        using var response = await ResetAsync(token);
        await AssertResetInvalidAsync(response);
    }

    private async Task DeleteIdentityAsync(Guid userId)
    {
        await using var db = NewDbContext();
        await db.DomainUsers.Where(u => u.Id == userId).ExecuteDeleteAsync();
        await db.Users.Where(u => u.Id == userId).ExecuteDeleteAsync();
    }

    private async Task<(string? Role, Guid? CompanyId, string? LinkedIn)> ReadDomainProfileAsync(Guid userId)
    {
        await using var db = NewDbContext();
        var profile = await db.DomainUsers.AsNoTracking().SingleAsync(u => u.Id == userId);
        return (profile.Role, profile.CompanyId, profile.LinkedInUrl);
    }

    private async Task<string[]> ReadRolesAsync(Guid userId)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<Urbanova.Infrastructure.Persistence.UrbanovaIdentityUser>>();
        var user = await users.FindByIdAsync(userId.ToString());
        return (await users.GetRolesAsync(user!)).OrderBy(role => role, StringComparer.Ordinal).ToArray();
    }
}
