using System.Net;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Urbanova.IntegrationTests;

/// <summary>
/// PR2 compatibility period: the legacy link keeps working, but link and OTP can never both
/// activate the account. Whichever succeeds first invalidates the other channel in the same
/// transaction; the link row is preserved for audit.
/// </summary>
public sealed class EmailOtpCoexistenceTests : EmailOtpTestBase
{
    [Fact]
    public async Task LinkVerification_StillVerifies_AndInvalidatesActiveOtp()
    {
        var email = UniqueEmail("coexist-link");
        var (linkToken, otp) = await RegisterAndCaptureAsync(email);

        var link = await VerifyLinkAsync(linkToken);
        link.StatusCode.Should().Be(HttpStatusCode.OK);
        (await link.Content.ReadAsStringAsync()).Should().Contain("Email verified. You can now sign in.");

        var identity = await IdentityAsync(email);
        identity.RequiresEmailVerification.Should().BeFalse();
        identity.EmailConfirmed.Should().BeTrue();

        await using (var db = NewDbContext())
        {
            var challenge = await db.EmailOtpChallenges.SingleAsync(c => c.UserId == identity.Id);
            challenge.InvalidatedAt.Should().NotBeNull(
                "link success invalidates the active OTP in the same transaction");
            challenge.ConsumedAt.Should().BeNull();

            var token = await db.EmailVerificationTokens.SingleAsync(t => t.UserId == identity.Id);
            token.ConsumedAt.Should().NotBeNull();
        }

        using var otpAttempt = await VerifyOtpAsync(email, otp);
        otpAttempt.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ReadProblemAsync(otpAttempt)).Code.Should().Be("VERIFICATION_INVALID",
            "an OTP cannot activate an account already verified by the link");
    }

    [Fact]
    public async Task OtpVerification_PreventsLegacyLink_AndPreservesTheLinkRow()
    {
        var email = UniqueEmail("coexist-otp");
        var (linkToken, otp) = await RegisterAndCaptureAsync(email);

        (await VerifyOtpAsync(email, otp)).StatusCode.Should().Be(HttpStatusCode.OK);

        using var linkAttempt = await VerifyLinkAsync(linkToken);
        linkAttempt.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ReadProblemAsync(linkAttempt)).Code.Should().Be("VERIFICATION_INVALID");

        var identity = await IdentityAsync(email);
        identity.RequiresEmailVerification.Should().BeFalse();
        identity.EmailConfirmed.Should().BeTrue();

        await using var db = NewDbContext();
        var token = await db.EmailVerificationTokens.SingleAsync(t => t.UserId == identity.Id);
        token.ConsumedAt.Should().NotBeNull(
            "the unused link is consumed by OTP success so it cannot be replayed");
        (await db.EmailOtpChallenges.CountAsync(c => c.UserId == identity.Id)).Should().Be(1,
            "the original challenge row remains for audit");
    }

    [Fact]
    public async Task ConcurrentLinkAndOtp_ProduceExactlyOneSuccess()
    {
        var email = UniqueEmail("coexist-concurrent");
        var (linkToken, otp) = await RegisterAndCaptureAsync(email);

        var responses = await Task.WhenAll(VerifyLinkAsync(linkToken), VerifyOtpAsync(email, otp));
        try
        {
            responses.Count(response => response.StatusCode == HttpStatusCode.OK).Should().Be(1,
                "the pending -> verified transition is a single serialized gate");
            responses.Count(response => response.StatusCode == HttpStatusCode.BadRequest).Should().Be(1);
        }
        finally
        {
            foreach (var response in responses)
                response.Dispose();
        }

        var identity = await IdentityAsync(email);
        identity.RequiresEmailVerification.Should().BeFalse();
        identity.EmailConfirmed.Should().BeTrue();

        await using var db = NewDbContext();
        var challenge = await db.EmailOtpChallenges.SingleAsync(c => c.UserId == identity.Id);
        var link = await db.EmailVerificationTokens.SingleAsync(t => t.UserId == identity.Id);
        (challenge.ConsumedAt is not null || challenge.InvalidatedAt is not null).Should().BeTrue();
        link.ConsumedAt.Should().NotBeNull();
    }
}
