using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Application.Auth;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// PR3 framework rate limits over HTTP: forgot-password is 5 requests/hour/IP and
/// reset-password is 10 requests/minute/IP. Both reject with the framework 429; each test gets
/// a fresh host over the guarded rate-limit database, so budgets do not leak between tests.
/// </summary>
public sealed class PasswordResetRateLimitTests : PasswordResetTestBase
{
    public override async Task InitializeAsync()
    {
        Factory = await ExclusiveTestDatabase.ResetAndCreateFactoryAsync();
        Email = Factory.Services.GetRequiredService<TestEmailSink>();
        Client = Factory.CreateClient();
    }

    [Fact]
    public async Task Forgot_SixthRequestInOneHour_Returns429()
    {
        var email = UniqueEmail("rate-forgot");

        for (var request = 1; request <= 5; request++)
        {
            using var allowed = await ForgotAsync(email);
            await AssertNeutralForgotAsync(allowed);
            allowed.StatusCode.Should().Be(HttpStatusCode.Accepted,
                $"request {request} is within the 5/hour budget");
        }

        using var limited = await ForgotAsync(email);
        limited.StatusCode.Should().Be((HttpStatusCode)429);
        (await limited.Content.ReadAsStringAsync()).Should().NotContain(email);
    }

    [Fact]
    public async Task Reset_EleventhRequestInOneMinute_Returns429()
    {
        var token = new string('A', 43);

        for (var request = 1; request <= 10; request++)
        {
            using var allowed = await ResetAsync(token);
            allowed.StatusCode.Should().Be(HttpStatusCode.BadRequest,
                $"request {request} is within the 10/minute budget and reaches the service");
            await AssertResetInvalidAsync(allowed);
        }

        using var limited = await ResetAsync(token);
        limited.StatusCode.Should().Be((HttpStatusCode)429);
        (await limited.Content.ReadAsStringAsync()).Should().NotContain(token);
    }
}
