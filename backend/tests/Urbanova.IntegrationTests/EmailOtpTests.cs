using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Urbanova.Application.Auth;

namespace Urbanova.IntegrationTests;

/// <summary>
/// PR2 OTP issuance and verification over HTTP: registration stamps one active challenge,
/// the single email carries the code and the fallback link, verification is generic on every
/// failure, attempts are capped/invalidated, and concurrent correct submissions yield exactly
/// one success with no tokens issued.
/// </summary>
public sealed class EmailOtpTests : EmailOtpTestBase
{
    [Fact]
    public async Task RegisterWithCompany_CreatesOneLinkAndOneActiveOtp_AndOneEmailWithBoth()
    {
        var email = UniqueEmail("otp-register");
        var (token, otp) = await RegisterAndCaptureAsync(email);

        otp.Should().MatchRegex("^[0-9]{6}$");
        var message = await Email.WaitForMessageAsync(m => m.To == email);
        message.Body.Should().Contain(otp)
            .And.Contain(token)
            .And.Contain("10 minutes")
            .And.Contain("24 hours")
            .And.Contain("ignore");

        await using var db = NewDbContext();
        var identity = await db.Users.SingleAsync(u => u.Email == email);
        identity.RequiresEmailVerification.Should().BeTrue();
        identity.EmailConfirmed.Should().BeFalse();

        (await db.EmailVerificationTokens.CountAsync(t => t.UserId == identity.Id)).Should().Be(1);
        var challenge = await db.EmailOtpChallenges.SingleAsync(c => c.UserId == identity.Id);
        challenge.ConsumedAt.Should().BeNull();
        challenge.InvalidatedAt.Should().BeNull();
        challenge.AttemptCount.Should().Be(0);
        challenge.ExpiresAt.Should().BeAfter(DateTimeOffset.UtcNow.AddMinutes(9));
        challenge.ExpiresAt.Should().BeBefore(DateTimeOffset.UtcNow.AddMinutes(11));
        challenge.CreatedBy.Should().Be(identity.Id);
        challenge.CodeHash.Should().Be(OtpCodes.HashCode(otp));
        challenge.CodeHash.Should().NotBe(otp, "the raw OTP is never persisted");
        challenge.CodeHash.Should().MatchRegex("^[0-9a-f]{64}$");

        var plainSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(otp)))
            .ToLowerInvariant();
        challenge.CodeHash.Should().NotBe(plainSha256,
            "OTP hashing must be keyed HMAC-SHA256, not a bare SHA-256");

        Email.Snapshot().Count(m => m.To == email).Should().Be(1,
            "one registration email carries both the OTP and the fallback link");
    }

    [Fact]
    public async Task DuplicateRegistration_CreatesNoOtpAndSendsNoSecondEmail()
    {
        var email = UniqueEmail("otp-duplicate");
        await RegisterAndCaptureAsync(email);

        var duplicate = await RegisterAsync(email);
        duplicate.StatusCode.Should().Be(HttpStatusCode.Accepted);

        await using var db = NewDbContext();
        var identity = await db.Users.SingleAsync(u => u.Email == email);
        (await db.EmailVerificationTokens.CountAsync(t => t.UserId == identity.Id)).Should().Be(1);
        (await db.EmailOtpChallenges.CountAsync(c => c.UserId == identity.Id)).Should().Be(1,
            "a duplicate registration must not mint a second challenge");

        await Task.Delay(200);
        Email.Snapshot().Count(m => m.To == email).Should().Be(1,
            "a duplicate registration must not enqueue a second email");
    }

    [Fact]
    public async Task CorrectOtp_VerifiesAccount_ReturnsNoTokens_AndConsumesBothChannels()
    {
        var email = UniqueEmail("otp-success");
        var (linkToken, otp) = await RegisterAndCaptureAsync(email);

        var verify = await VerifyOtpAsync(email, otp);
        verify.StatusCode.Should().Be(HttpStatusCode.OK);
        var raw = await verify.Content.ReadAsStringAsync();
        raw.Should().Contain("Email verified. You can now sign in.");
        raw.Should().NotContain("accessToken").And.NotContain("refreshToken");
        raw.Should().NotContain(otp);

        await using (var db = NewDbContext())
        {
            var identity = await db.Users.SingleAsync(u => u.Email == email);
            identity.RequiresEmailVerification.Should().BeFalse();
            identity.EmailConfirmed.Should().BeTrue();

            var challenge = await db.EmailOtpChallenges.SingleAsync(c => c.UserId == identity.Id);
            challenge.ConsumedAt.Should().NotBeNull("success consumes the OTP exactly once");
            challenge.InvalidatedAt.Should().BeNull();

            var link = await db.EmailVerificationTokens.SingleAsync(t => t.UserId == identity.Id);
            link.ConsumedAt.Should().NotBeNull(
                "OTP verification consumes any outstanding link in the same transaction");
        }

        // The link cannot be replayed after OTP success.
        (await VerifyLinkAsync(linkToken)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var login = await LoginAsync(email);
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = (await login.Content.ReadFromJsonAsync<AuthResponse>())!;
        auth.AccessToken.Should().NotBeNullOrWhiteSpace();
        auth.RefreshToken.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task WrongOtp_ReturnsTheGenericError_AndIncrementsAttempts()
    {
        var email = UniqueEmail("otp-wrong");
        var (_, otp) = await RegisterAndCaptureAsync(email);
        var wrong = WrongCode(otp);

        var res = await VerifyOtpAsync(email, wrong);
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        res.Content.Headers.ContentType!.MediaType.Should().Be("application/json",
            "service ProblemDetails keep the existing Auth media type");
        var (code, detail) = await ReadProblemAsync(res);
        code.Should().Be("VERIFICATION_INVALID");
        detail.Should().Be("The verification code is invalid or has expired.");
        var raw = await res.Content.ReadAsStringAsync();
        raw.Should().NotContain(email).And.NotContain(wrong);

        var identity = await IdentityAsync(email);
        var challenge = await LatestChallengeAsync(identity.Id);
        challenge.AttemptCount.Should().Be(1);
        challenge.InvalidatedAt.Should().BeNull();
        challenge.ConsumedAt.Should().BeNull();
    }

    [Fact]
    public async Task FifthWrongAttempt_InvalidatesTheCode_AndCorrectCodeThenFails()
    {
        var email = UniqueEmail("otp-exhaust");
        var (_, otp) = await RegisterAndCaptureAsync(email);
        var wrong = WrongCode(otp);

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            using var res = await VerifyOtpAsync(email, wrong);
            res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var challenge = await LatestChallengeAsync((await IdentityAsync(email)).Id);
            challenge.AttemptCount.Should().Be(attempt);
            challenge.InvalidatedAt.Should().BeNull();
        }

        using (var fifth = await VerifyOtpAsync(email, wrong))
        {
            fifth.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var (code, _) = await ReadProblemAsync(fifth);
            code.Should().Be("VERIFICATION_INVALID");
        }

        var identity = await IdentityAsync(email);
        var exhausted = await LatestChallengeAsync(identity.Id);
        exhausted.AttemptCount.Should().Be(5);
        exhausted.InvalidatedAt.Should().NotBeNull("the fifth wrong attempt invalidates the OTP");

        using var correct = await VerifyOtpAsync(email, otp);
        correct.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ReadProblemAsync(correct)).Code.Should().Be("VERIFICATION_INVALID");

        var after = await LatestChallengeAsync(identity.Id);
        after.AttemptCount.Should().Be(5, "no attempt may be counted after invalidation");
        after.ConsumedAt.Should().BeNull();
        (await IdentityAsync(email)).RequiresEmailVerification.Should().BeTrue(
            "a failed verification never activates the account");
    }

    [Fact]
    public async Task ExpiredOtp_FailsGenerically_WithoutConsumingTheAccount()
    {
        var email = UniqueEmail("otp-expired");
        var (_, otp) = await RegisterAndCaptureAsync(email);

        var identityBefore = await IdentityAsync(email);
        await using (var db = NewDbContext())
        {
            var challenge = await db.EmailOtpChallenges
                .SingleAsync(c => c.UserId == identityBefore.Id);
            challenge.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }

        using var res = await VerifyOtpAsync(email, otp);
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ReadProblemAsync(res)).Code.Should().Be("VERIFICATION_INVALID");

        var identity = await IdentityAsync(email);
        identity.RequiresEmailVerification.Should().BeTrue();
        var challengeAfter = await LatestChallengeAsync(identity.Id);
        challengeAfter.ConsumedAt.Should().BeNull();
        challengeAfter.AttemptCount.Should().Be(0, "expiry is not a wrong-code attempt");
    }

    [Fact]
    public async Task ConsumedOtp_FailsGenericallyOnReplay()
    {
        var email = UniqueEmail("otp-replay");
        var (_, otp) = await RegisterAndCaptureAsync(email);

        (await VerifyOtpAsync(email, otp)).StatusCode.Should().Be(HttpStatusCode.OK);
        using var replay = await VerifyOtpAsync(email, otp);
        replay.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ReadProblemAsync(replay)).Code.Should().Be("VERIFICATION_INVALID");

        var challenge = await LatestChallengeAsync((await IdentityAsync(email)).Id);
        challenge.ConsumedAt.Should().NotBeNull("the first success consumed the only OTP");
    }

    [Fact]
    public async Task UnknownEmail_AndAlreadyVerifiedAccount_ShareTheSameGenericFailure()
    {
        var unknownEmail = UniqueEmail("otp-unknown");
        using var unknown = await VerifyOtpAsync(unknownEmail, "123456");
        unknown.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var unknownProblem = await ReadProblemAsync(unknown);

        var email = UniqueEmail("otp-verified");
        var (_, otp) = await RegisterAndCaptureAsync(email);
        (await VerifyOtpAsync(email, otp)).StatusCode.Should().Be(HttpStatusCode.OK);

        using var verified = await VerifyOtpAsync(email, otp);
        verified.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var verifiedProblem = await ReadProblemAsync(verified);

        unknownProblem.Code.Should().Be("VERIFICATION_INVALID");
        unknownProblem.Should().Be(verifiedProblem,
            "unknown, wrong, expired and already-verified all share one safe response");
    }

    [Fact]
    public async Task ConcurrentCorrectSubmissions_ProduceExactlyOneSuccess()
    {
        var email = UniqueEmail("otp-concurrent");
        var (_, otp) = await RegisterAndCaptureAsync(email);

        var attempts = await Task.WhenAll(Enumerable.Range(0, 5)
            .Select(_ => VerifyOtpAsync(email, otp)));

        try
        {
            attempts.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1,
                "the account flips from pending to verified exactly once");
            attempts.Count(r => r.StatusCode == HttpStatusCode.BadRequest).Should().Be(4);

            var identity = await IdentityAsync(email);
            identity.RequiresEmailVerification.Should().BeFalse();
            var challenge = await LatestChallengeAsync(identity.Id);
            challenge.ConsumedAt.Should().NotBeNull();
        }
        finally
        {
            foreach (var response in attempts)
                response.Dispose();
        }
    }

    [Fact]
    public async Task NoSubmittedOtp_AppearsInResponsesOrPersistence()
    {
        var email = UniqueEmail("otp-secret");
        var (_, otp) = await RegisterAndCaptureAsync(email);

        using var wrong = await VerifyOtpAsync(email, WrongCode(otp));
        var rawResponse = await wrong.Content.ReadAsStringAsync();
        rawResponse.Should().NotContain(otp);

        await using var db = NewDbContext();
        var identity = await db.Users.SingleAsync(u => u.Email == email);
        var challenge = await db.EmailOtpChallenges.SingleAsync(c => c.UserId == identity.Id);
        challenge.CodeHash.Should().NotBe(otp);
        challenge.CodeHash.Should().HaveLength(64);
        challenge.CodeHash.Should().Be(OtpCodes.HashCode(otp));
    }
}
