using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Application.Auth;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// PR2 framework rate limits over HTTP: OTP verification is 10 requests/minute/IP and resend
/// is 5 requests/hour/IP, both rejecting with 429 and no account-specific information. Each
/// test gets a fresh host, so limiter budgets are isolated from every other test.
/// </summary>
public sealed class EmailOtpRateLimitTests : EmailOtpTestBase
{
    public override async Task InitializeAsync()
    {
        Factory = await ExclusiveTestDatabase.ResetAndCreateFactoryAsync();
        Email = Factory.Services.GetRequiredService<TestEmailSink>();
        Client = Factory.CreateClient();
    }

    [Fact]
    public async Task OtpVerification_EleventhRequestInOneMinute_Returns429()
    {
        var email = UniqueEmail("rate-otp");

        for (var request = 1; request <= 10; request++)
        {
            using var allowed = await VerifyOtpAsync(email, "123456");
            allowed.StatusCode.Should().Be(HttpStatusCode.BadRequest,
                $"request {request} is within the 10/minute budget and reaches validation/service");
        }

        using var limited = await VerifyOtpAsync(email, "123456");
        limited.StatusCode.Should().Be((HttpStatusCode)429);
        (await limited.Content.ReadAsStringAsync()).Should().NotContain(email);
    }

    [Fact]
    public async Task Resend_SixthRequestInOneHour_Returns429()
    {
        var email = UniqueEmail("rate-resend");

        for (var request = 1; request <= 5; request++)
        {
            using var allowed = await Client.PostAsJsonAsync(
                "/api/auth/resend-verification", new ResendVerificationRequest(email));
            allowed.StatusCode.Should().Be(HttpStatusCode.Accepted,
                $"request {request} is within the 5/hour budget");
        }

        using var limited = await Client.PostAsJsonAsync(
            "/api/auth/resend-verification", new ResendVerificationRequest(email));
        limited.StatusCode.Should().Be((HttpStatusCode)429);
        (await limited.Content.ReadAsStringAsync()).Should().NotContain(email);
    }
}
