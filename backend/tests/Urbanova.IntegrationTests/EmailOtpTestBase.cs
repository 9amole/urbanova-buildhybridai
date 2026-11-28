using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Application.Auth;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Shared setup for the PR2 OTP/resend HTTP tests. Mirrors the existing verification suite:
/// a real host over the dedicated test database (never Urbanova_Dev), rebuilt from migrations
/// per test, with all email captured in memory by <see cref="TestEmailSink"/>.
/// </summary>
public abstract class EmailOtpTestBase : IAsyncLifetime
{
    protected WebApplicationFactory<Program> Factory = null!;
    protected HttpClient Client = null!;
    protected TestEmailSink Email = null!;

    /// <summary>
    /// Optional class-specific DI adjustments (capturing logger, EF interceptor) applied after
    /// the standard test-host wiring. Defaults to none for the behavior-only suites.
    /// </summary>
    protected virtual Action<IServiceCollection>? ConfigureTestServices => null;

    public virtual async Task InitializeAsync()
    {
        Factory = await ExclusiveTestDatabase.ResetAndCreateFactoryAsync(
            configureTestServices: ConfigureTestServices);
        Email = Factory.Services.GetRequiredService<TestEmailSink>();

        Client = Factory.CreateClient();
    }

    public virtual async Task DisposeAsync()
    {
        Client.Dispose();
        await Factory.DisposeAsync();
    }

    protected static string UniqueEmail(string prefix) => $"{prefix}-{Guid.NewGuid():N}@example.com";

    protected static RegisterWithCompanyRequest NewRequest(string email) => new(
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

    protected Task<HttpResponseMessage> RegisterAsync(string email) =>
        Client.PostAsJsonAsync("/api/auth/register-with-company", NewRequest(email));

    /// <summary>Registers a wizard account and returns both secrets from the single email.</summary>
    protected async Task<(string Token, string Otp)> RegisterAndCaptureAsync(string email)
    {
        (await RegisterAsync(email)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        var message = await Email.WaitForMessageAsync(m => m.To == email);
        return (TestEmailSink.ExtractVerificationToken(message), TestEmailSink.ExtractOtp(message));
    }

    protected Task<HttpResponseMessage> VerifyOtpAsync(string email, string code) =>
        Client.PostAsJsonAsync("/api/auth/verify-email/otp", new VerifyEmailOtpRequest(email, code));

    protected Task<HttpResponseMessage> ResendAsync(string email) =>
        Client.PostAsJsonAsync("/api/auth/resend-verification", new ResendVerificationRequest(email));

    protected Task<HttpResponseMessage> VerifyLinkAsync(string token) =>
        Client.PostAsJsonAsync("/api/auth/verify-email", new VerifyEmailRequest(token));

    protected Task<HttpResponseMessage> LoginAsync(string email) =>
        Client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, "Str0ng!Pass1"));

    protected AppDbContext NewDbContext() =>
        Factory.Services.CreateScope().ServiceProvider.GetRequiredService<AppDbContext>();

    protected ITokenService TokenService =>
        Factory.Services.CreateScope().ServiceProvider.GetRequiredService<ITokenService>();

    protected IEmailOtpCodeService OtpCodes =>
        Factory.Services.CreateScope().ServiceProvider.GetRequiredService<IEmailOtpCodeService>();

    protected static async Task<(string Code, string Detail)> ReadProblemAsync(HttpResponseMessage res)
    {
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        return (doc.RootElement.GetProperty("code").GetString()!,
            doc.RootElement.GetProperty("detail").GetString()!);
    }

    protected static string WrongCode(string actual) =>
        actual == "000000" ? "000001" : "000000";

    protected async Task<EmailOtpChallenge> LatestChallengeAsync(Guid userId)
    {
        await using var db = NewDbContext();
        return await db.EmailOtpChallenges
            .AsNoTracking()
            .Where(c => c.UserId == userId)
            .OrderByDescending(c => c.CreatedAt)
            .FirstAsync();
    }

    /// <summary>Moves the latest issuance into the past so cooldown/limit windows can be exercised.</summary>
    protected async Task AgeLatestChallengeAsync(Guid userId, TimeSpan age)
    {
        await using var db = NewDbContext();
        var challenge = await db.EmailOtpChallenges
            .Where(c => c.UserId == userId)
            .OrderByDescending(c => c.CreatedAt)
            .FirstAsync();
        challenge.CreatedAt = DateTimeOffset.UtcNow - age;
        await db.SaveChangesAsync();
    }

    protected async Task<UrbanovaIdentityUser> IdentityAsync(string email)
    {
        await using var db = NewDbContext();
        return await db.Users.AsNoTracking().SingleAsync(u => u.Email == email);
    }
}
