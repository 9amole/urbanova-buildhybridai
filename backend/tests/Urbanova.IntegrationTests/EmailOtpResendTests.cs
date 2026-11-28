using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Application.Auth;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// PR2 resend behavior over HTTP: pending accounts get exactly one new OTP after the 60-second
/// cooldown, the previous OTP is invalidated, account-specific cooldown/hourly-limit decisions
/// stay neutral, unknown/verified accounts never receive mail, and parallel resends cannot
/// leave multiple active OTPs.
/// </summary>
public sealed class EmailOtpResendTests : EmailOtpTestBase
{
    private const string NeutralMessage =
        "If this account requires verification, a new code has been sent.";

    private static async Task AssertNeutralAcceptedAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("message").GetString().Should().Be(NeutralMessage);
    }

    [Fact]
    public async Task Resend_AfterCooldown_InvalidatesOldOtp_AndNewOtpWorks()
    {
        var email = UniqueEmail("resend-success");
        var (_, oldOtp) = await RegisterAndCaptureAsync(email);
        var identity = await IdentityAsync(email);

        await AgeLatestChallengeAsync(identity.Id, TimeSpan.FromSeconds(61));

        using var resend = await ResendAsync(email);
        await AssertNeutralAcceptedAsync(resend);

        var messages = await Email.WaitForMessageCountAsync(m => m.To == email, 2);
        var newOtp = TestEmailSink.ExtractOtp(messages[^1]);
        messages[^1].Body.Should().Contain("10 minutes");

        await using (var db = NewDbContext())
        {
            var challenges = await db.EmailOtpChallenges
                .Where(c => c.UserId == identity.Id)
                .OrderBy(c => c.CreatedAt)
                .ToListAsync();
            challenges.Should().HaveCount(2);
            challenges[0].InvalidatedAt.Should().NotBeNull("resend invalidates the previous OTP");
            challenges[0].ConsumedAt.Should().BeNull();
            challenges[1].ConsumedAt.Should().BeNull();
            challenges[1].InvalidatedAt.Should().BeNull();
            challenges[1].ExpiresAt.Should().BeAfter(DateTimeOffset.UtcNow.AddMinutes(9));
        }

        using (var oldCode = await VerifyOtpAsync(email, oldOtp))
        {
            oldCode.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await ReadProblemAsync(oldCode)).Code.Should().Be("VERIFICATION_INVALID");
        }

        using var newCode = await VerifyOtpAsync(email, newOtp);
        newCode.StatusCode.Should().Be(HttpStatusCode.OK);
        (await IdentityAsync(email)).RequiresEmailVerification.Should().BeFalse();
    }

    [Fact]
    public async Task ImmediateResend_IsNeutral_AndCreatesNoEmailOrChallenge()
    {
        var email = UniqueEmail("resend-cooldown");
        await RegisterAndCaptureAsync(email);
        var identity = await IdentityAsync(email);

        using var resend = await ResendAsync(email);
        await AssertNeutralAcceptedAsync(resend);

        await Task.Delay(200);
        Email.Snapshot().Count(m => m.To == email).Should().Be(1,
            "the 60-second cooldown suppresses the resend email");
        await using var db = NewDbContext();
        (await db.EmailOtpChallenges.CountAsync(c => c.UserId == identity.Id)).Should().Be(1,
            "the cooldown creates no new challenge");
    }

    [Fact]
    public async Task CooldownDecision_IsIndistinguishableFromUnknownEmail()
    {
        var pendingEmail = UniqueEmail("resend-neutral-pending");
        await RegisterAndCaptureAsync(pendingEmail);
        using var cooldown = await ResendAsync(pendingEmail);
        var cooldownBody = await cooldown.Content.ReadAsStringAsync();

        var unknownEmail = UniqueEmail("resend-neutral-unknown");
        using var unknown = await ResendAsync(unknownEmail);
        var unknownBody = await unknown.Content.ReadAsStringAsync();

        cooldown.StatusCode.Should().Be(HttpStatusCode.Accepted);
        unknown.StatusCode.Should().Be(HttpStatusCode.Accepted);
        cooldownBody.Should().Be(unknownBody,
            "account-specific cooldown decisions must not reveal account state");
        Email.Snapshot().Should().NotContain(m => m.To == unknownEmail);
    }

    [Fact]
    public async Task SixthIssuanceWithinRollingHour_IsBlockedNeutrally()
    {
        var email = UniqueEmail("resend-hour-limit");
        await RegisterAndCaptureAsync(email);
        var identity = await IdentityAsync(email);

        // Seed four additional historic issuances so the account already has five in the
        // rolling hour. All are closed and older than the cooldown, so only the hourly budget
        // can block the next resend (no framework 429 is involved).
        await using (var db = NewDbContext())
        {
            var now = DateTimeOffset.UtcNow;
            for (var i = 0; i < 4; i++)
            {
                db.EmailOtpChallenges.Add(new EmailOtpChallenge
                {
                    UserId = identity.Id,
                    CodeHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                    ExpiresAt = now.AddMinutes(-5),
                    AttemptCount = 0,
                    ConsumedAt = now.AddMinutes(-5),
                    CreatedBy = identity.Id,
                });
            }
            await db.SaveChangesAsync();

            foreach (var challenge in await db.EmailOtpChallenges
                         .Where(c => c.UserId == identity.Id)
                         .ToListAsync())
            {
                challenge.CreatedAt = now.AddMinutes(-2);
            }
            await db.SaveChangesAsync();
        }

        using var resend = await ResendAsync(email);
        await AssertNeutralAcceptedAsync(resend);

        await Task.Delay(200);
        Email.Snapshot().Count(m => m.To == email).Should().Be(1,
            "the sixth issuance must not send an email");
        await using var check = NewDbContext();
        (await check.EmailOtpChallenges.CountAsync(c => c.UserId == identity.Id)).Should().Be(5,
            "the rolling-hour budget allows five issuances and no sixth row");
    }

    [Fact]
    public async Task UnknownAndVerifiedAccounts_ReturnIdenticalNeutral202_WithNoMailOrChallenge()
    {
        var unknownEmail = UniqueEmail("resend-unknown");
        using var unknown = await ResendAsync(unknownEmail);
        var unknownBody = await unknown.Content.ReadAsStringAsync();

        var verifiedEmail = UniqueEmail("resend-verified");
        var (_, otp) = await RegisterAndCaptureAsync(verifiedEmail);
        (await VerifyOtpAsync(verifiedEmail, otp)).StatusCode.Should().Be(HttpStatusCode.OK);

        var identity = await IdentityAsync(verifiedEmail);
        var challengesBefore = await CountChallengesAsync(identity.Id);
        var emailsBefore = Email.Snapshot().Count(m => m.To == verifiedEmail);

        using var verified = await ResendAsync(verifiedEmail);
        var verifiedBody = await verified.Content.ReadAsStringAsync();

        unknown.StatusCode.Should().Be(HttpStatusCode.Accepted);
        verified.StatusCode.Should().Be(HttpStatusCode.Accepted);
        unknownBody.Should().Be(verifiedBody, "the neutral 202 body is byte-identical");

        await Task.Delay(200);
        Email.Snapshot().Count(m => m.To == verifiedEmail).Should().Be(emailsBefore,
            "a verified account receives no resend email");
        Email.Snapshot().Should().NotContain(m => m.To == unknownEmail);
        (await CountChallengesAsync(identity.Id)).Should().Be(challengesBefore,
            "neither unknown nor verified accounts get a new challenge");
    }

    [Fact]
    public async Task ParallelResends_CreateAtMostOneNewActiveChallengeAndOneEmail()
    {
        var email = UniqueEmail("resend-parallel");
        await RegisterAndCaptureAsync(email);
        var identity = await IdentityAsync(email);
        await AgeLatestChallengeAsync(identity.Id, TimeSpan.FromSeconds(61));

        var responses = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => ResendAsync(email)));
        try
        {
            responses.Should().OnlyContain(response => response.StatusCode == HttpStatusCode.Accepted,
                "parallel resends stay neutral even when only one wins the issuance race");
        }
        finally
        {
            foreach (var response in responses)
                response.Dispose();
        }

        var messages = await Email.WaitForMessageCountAsync(m => m.To == email, 2, TimeSpan.FromSeconds(5));
        messages.Should().HaveCount(2, "exactly one parallel resend may enqueue an email");

        await using var db = NewDbContext();
        var challenges = await db.EmailOtpChallenges
            .Where(c => c.UserId == identity.Id)
            .ToListAsync();
        challenges.Should().HaveCount(2, "the initial challenge plus exactly one resend");
        challenges.Count(c => c.ConsumedAt is null && c.InvalidatedAt is null).Should().Be(1,
            "the filtered unique index permits exactly one active OTP");
    }

    [Fact]
    public async Task LegacyPendingAccountWithNoOtpRow_FirstParallelResends_IssueExactlyOneChallengeAndEmail()
    {
        // Pre-PR2 data: a pending account with a verification link but no OTP row at all, so
        // the challenge-table lock has nothing to serialize on. The resend transaction must
        // still issue exactly one challenge and one email across parallel first requests.
        var email = UniqueEmail("resend-legacy-parallel");
        var rawLink = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        var userId = await CreateLegacyPendingAccountAsync(email, rawLink);

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => ResendAsync(email)));
        try
        {
            responses.Should().OnlyContain(response => response.StatusCode == HttpStatusCode.Accepted,
                "parallel first resends stay neutral on a legacy account with no challenge row");
            var bodies = new List<string>();
            foreach (var response in responses)
                bodies.Add(await response.Content.ReadAsStringAsync());
            bodies.Should().OnlyContain(body => body == bodies[0],
                "the neutral 202 body is byte-identical for every request");
        }
        finally
        {
            foreach (var response in responses)
                response.Dispose();
        }

        await Task.Delay(300);
        var messages = Email.Snapshot().Where(m => m.To == email).ToArray();
        messages.Should().HaveCount(1, "exactly one parallel first resend may enqueue an email");

        await using (var db = NewDbContext())
        {
            var challenges = await db.EmailOtpChallenges
                .Where(c => c.UserId == userId)
                .ToListAsync();
            challenges.Should().HaveCount(1, "the first resend creates exactly one challenge row");
            challenges.Count(c => c.ConsumedAt is null && c.InvalidatedAt is null).Should().Be(1);

            // The pre-existing legacy link must survive the resend (coexistence)...
            var link = await db.EmailVerificationTokens.SingleAsync(t => t.UserId == userId);
            link.ConsumedAt.Should().BeNull("a resend must not consume or invalidate the legacy link");
        }

        var otp = TestEmailSink.ExtractOtp(messages[0]);
        using (var verify = await VerifyOtpAsync(email, otp))
            verify.StatusCode.Should().Be(HttpStatusCode.OK,
                "the single issued OTP verifies the legacy pending account");

        var identity = await IdentityAsync(email);
        identity.RequiresEmailVerification.Should().BeFalse();
        identity.EmailConfirmed.Should().BeTrue();

        // ...and the coexistence rule consumes it once the OTP succeeds.
        using var linkAttempt = await VerifyLinkAsync(rawLink);
        linkAttempt.StatusCode.Should().Be(HttpStatusCode.BadRequest,
            "OTP success consumes the legacy link token");
    }

    private async Task<Guid> CreateLegacyPendingAccountAsync(string email, string rawLink)
    {
        using var scope = Factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<UrbanovaIdentityUser>>();
        var tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var user = new UrbanovaIdentityUser
        {
            UserName = email,
            Email = email,
            DisplayName = "Legacy Pending",
            RequiresEmailVerification = true,
        };
        (await userManager.CreateAsync(user, "Str0ng!Pass1")).Succeeded.Should().BeTrue();

        db.EmailVerificationTokens.Add(new EmailVerificationToken
        {
            UserId = user.Id,
            TokenHash = tokens.HashEmailVerificationToken(rawLink),
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(24),
            CreatedBy = user.Id,
        });
        await db.SaveChangesAsync();
        return user.Id;
    }

    private async Task<int> CountChallengesAsync(Guid userId)
    {
        await using var db = NewDbContext();
        return await db.EmailOtpChallenges.CountAsync(c => c.UserId == userId);
    }
}
