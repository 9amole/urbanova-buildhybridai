using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Urbanova.Application.Auth;

namespace Urbanova.IntegrationTests;

/// <summary>
/// PR3 HTTP-test setup: real host over the guarded test database (never Urbanova_Dev), all mail
/// captured in memory, legacy and wizard account helpers, and exact neutral/success assertions.
/// </summary>
public abstract class PasswordResetTestBase : EmailOtpTestBase
{
    protected const string NeutralForgotMessage =
        "If an account exists for this email, a password reset link has been sent.";
    protected const string ResetSuccessMessage =
        "Your password has been reset. You can now sign in.";
    protected const string ResetInvalidDetail =
        "The password reset link is invalid or has expired.";
    protected const string OldPassword = "Str0ng!Pass1";
    protected const string NewPassword = "N3w!Passw0rd";

    protected const string ResetMailSubject = "Reset your Urbanova password";

    protected static bool IsResetMail(Urbanova.Application.Email.EmailMessage message) =>
        message.Subject == ResetMailSubject;

    protected Task<HttpResponseMessage> RegisterLegacyAsync(string email, string password = OldPassword) =>
        Client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, password, null));

    protected async Task<AuthResponse> RegisterLegacyAndReadAsync(
        string email, string password = OldPassword)
    {
        using var response = await RegisterLegacyAsync(email, password);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
    }

    protected Task<HttpResponseMessage> ForgotAsync(string email) =>
        Client.PostAsJsonAsync("/api/auth/forgot-password", new ForgotPasswordRequest(email));

    protected Task<HttpResponseMessage> ResetAsync(
        string token, string password = NewPassword, string? confirm = null) =>
        Client.PostAsJsonAsync(
            "/api/auth/reset-password",
            new ResetPasswordRequest(token, password, confirm ?? password));

    protected Task<HttpResponseMessage> LoginWithAsync(string email, string password) =>
        Client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));

    protected Task<HttpResponseMessage> RefreshAsync(string refreshToken) =>
        Client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(refreshToken));

    protected static async Task AssertNeutralForgotAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("message").GetString().Should().Be(NeutralForgotMessage);
    }

    protected async Task<string> ForgotAndCaptureTokenAsync(string email)
    {
        var before = Email.Snapshot().Count(message => message.To == email && IsResetMail(message));

        using var response = await ForgotAsync(email);
        await AssertNeutralForgotAsync(response);

        var messages = await Email.WaitForMessageCountAsync(
            message => message.To == email && IsResetMail(message), before + 1);
        return TestEmailSink.ExtractPasswordResetToken(messages.Last());
    }

    protected async Task<string> RegisterLegacyAndGetResetTokenAsync(string email)
    {
        await RegisterLegacyAndReadAsync(email);
        return await ForgotAndCaptureTokenAsync(email);
    }

    protected static async Task<(string Code, string Title, string Detail, string? TraceId)>
        ReadResetProblemAsync(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        return (root.GetProperty("code").GetString()!,
            root.GetProperty("title").GetString()!,
            root.GetProperty("detail").GetString()!,
            root.TryGetProperty("traceId", out var trace) ? trace.GetString() : null);
    }

    protected static async Task<string[]> ReadValidationErrorsAsync(
        HttpResponseMessage response, string field = "NewPassword")
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("errors").GetProperty(field)
            .EnumerateArray().Select(e => e.GetString()!).ToArray();
    }

    protected static async Task AssertResetInvalidAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        var (code, title, detail, traceId) = await ReadResetProblemAsync(response);
        code.Should().Be("RESET_INVALID");
        title.Should().Be("RESET_INVALID");
        detail.Should().Be(ResetInvalidDetail);
        traceId.Should().NotBeNullOrWhiteSpace();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("instance").GetString().Should().Be("/api/auth/reset-password");
        doc.RootElement.GetProperty("status").GetInt32().Should().Be(400);
    }

    protected async Task AgeLatestResetTokenAsync(Guid userId, TimeSpan age)
    {
        await using var db = NewDbContext();
        var token = await db.PasswordResetTokens
            .Where(t => t.UserId == userId)
            .OrderByDescending(t => t.CreatedAt)
            .FirstAsync();
        token.CreatedAt = DateTimeOffset.UtcNow - age;
        await db.SaveChangesAsync();
    }

    protected async Task SeedInvalidatedIssuancesAsync(Guid userId, int count, TimeSpan age)
    {
        await using var db = NewDbContext();
        var rows = new List<Urbanova.Domain.Entities.PasswordResetToken>();
        for (var i = 0; i < count; i++)
        {
            var (_, hash) = TokenService.CreatePasswordResetToken();
            var row = new Urbanova.Domain.Entities.PasswordResetToken
            {
                UserId = userId,
                TokenHash = hash,
                ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(30),
                InvalidatedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
                CreatedBy = userId,
            };
            rows.Add(row);
            db.PasswordResetTokens.Add(row);
        }
        await db.SaveChangesAsync();

        // SaveChanges stamps Added rows with "now"; age the seeded history afterwards.
        var agedAt = DateTimeOffset.UtcNow - age;
        var ids = rows.Select(row => row.Id).ToArray();
        await db.PasswordResetTokens
            .Where(row => ids.Contains(row.Id))
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.CreatedAt, agedAt));
    }

    protected async Task<(string RawToken, Guid TokenId)> AddResetTokenAsync(
        Guid userId,
        DateTimeOffset? expiresAt = null,
        DateTimeOffset? invalidatedAt = null,
        DateTimeOffset? consumedAt = null)
    {
        await using var db = NewDbContext();
        var (raw, hash) = TokenService.CreatePasswordResetToken();
        var row = new Urbanova.Domain.Entities.PasswordResetToken
        {
            UserId = userId,
            TokenHash = hash,
            ExpiresAt = expiresAt ?? DateTimeOffset.UtcNow.AddMinutes(30),
            InvalidatedAt = invalidatedAt,
            ConsumedAt = consumedAt,
            CreatedBy = userId,
        };
        db.PasswordResetTokens.Add(row);
        await db.SaveChangesAsync();
        return (raw, row.Id);
    }
}
