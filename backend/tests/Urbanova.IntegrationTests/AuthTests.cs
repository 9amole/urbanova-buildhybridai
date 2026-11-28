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
/// Phase 3: auth over HTTP against LocalDB (requires MSSQLLocalDB).
/// Each test rebuilds Urbanova_Test via migrations; the suite's shared test-host wiring
/// (TestApp) verifies the resolved database, so this suite never targets Urbanova_Dev.
/// </summary>
[Collection(IntegrationDbCollection.Name)]
public sealed class AuthTests : IntegrationDbTestBase
{
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public AuthTests(IntegrationDbFixture fixture) : base(fixture)
    {
    }

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();

        // The collection fixture owns the host and schema: migrations ran once, and the base
        // reset emptied the data. TestApp has already proven the host resolves Urbanova_Test,
        // never Urbanova_Dev.
        _factory = Factory;
        _client = CreateClient();
    }

    public override async Task DisposeAsync()
    {
        _client.Dispose();
        await base.DisposeAsync();
    }

    private static string UniqueEmail(string prefix) => $"{prefix}-{Guid.NewGuid():N}@example.com";

    private async Task<AuthResponse> RegisterAsync(string? email = null, string password = "Str0ng!Pass1")
    {
        var res = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest(email ?? UniqueEmail("user"), password, "Test User"));
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await res.Content.ReadFromJsonAsync<AuthResponse>();
        body.Should().NotBeNull();
        return body!;
    }

    [Fact]
    public async Task Register_Returns201WithTokens()
    {
        var body = await RegisterAsync();
        body.AccessToken.Should().NotBeNullOrWhiteSpace();
        body.RefreshToken.Should().NotBeNullOrWhiteSpace();
        body.UserId.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Register_DuplicateEmail_Returns202Neutral()
    {
        var email = UniqueEmail("dup");
        await RegisterAsync(email);
        var res = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest(email, "Str0ng!Pass1", null));
        res.StatusCode.Should().Be(HttpStatusCode.Accepted);
        // Neutral: no tokens issued, no existence signal beyond the shared message.
        var body = await res.Content.ReadAsStringAsync();
        body.Should().NotContain("accessToken");
    }

    [Fact]
    public async Task Register_InvalidBody_Returns400()
    {
        var res = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest("not-an-email", "short", null));
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task EmptyObject_OnEveryAuthPostRoute_ReturnsApprovedValidationProblem()
    {
        var routes = new[]
        {
            ("/api/auth/register", "Email"),
            ("/api/auth/register-with-company", "FullName"),
            ("/api/auth/login", "Email"),
            ("/api/auth/verify-email", "Token"),
            ("/api/auth/verify-email/otp", "Email"),
            ("/api/auth/resend-verification", "Email"),
            ("/api/auth/refresh", "RefreshToken"),
        };

        foreach (var (path, expectedField) in routes)
        {
            var res = await _client.PostAsJsonAsync(path, new { });
            await AssertValidationProblemAsync(res, path, expectedField);
        }
    }

    [Fact]
    public async Task RegisterWithCompany_MissingConfirmPassword_ReturnsApprovedValidationProblem()
    {
        // The rest of the payload is valid, so only the omitted confirmation can fail.
        var res = await _client.PostAsJsonAsync("/api/auth/register-with-company", new
        {
            fullName = "Confirm Test",
            email = UniqueEmail("missing-confirm"),
            password = "Str0ng!Pass1",
            phoneNumber = "+1 555 010 2030",
            role = "Site Engineer",
            linkedIn = "https://www.linkedin.com/in/confirm-test",
            company = new
            {
                name = "Confirm Test Firm",
                companyType = "Engineering Firm",
                companySize = "11-50",
                industry = "Construction",
                country = "United Arab Emirates",
                city = "Dubai",
            },
        });

        var raw = await AssertValidationProblemAsync(
            res, "/api/auth/register-with-company", "ConfirmPassword");
        raw.Should().NotContain("Str0ng!Pass1");
    }

    private static async Task<string> AssertValidationProblemAsync(
        HttpResponseMessage response,
        string expectedPath,
        string expectedField)
    {
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");

        var raw = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;

        root.GetProperty("status").GetInt32().Should().Be(400);
        root.GetProperty("title").GetString().Should().Be("VALIDATION_FAILED");
        root.GetProperty("type").GetString().Should().Be("https://urbanova.local/errors/validation_failed");
        root.GetProperty("detail").GetString().Should().Be("One or more fields are invalid.");
        root.GetProperty("instance").GetString().Should().Be(expectedPath);
        root.GetProperty("code").GetString().Should().Be("VALIDATION_FAILED");
        root.GetProperty("traceId").GetString().Should().NotBeNullOrWhiteSpace();

        var errors = root.GetProperty("errors");
        errors.TryGetProperty(expectedField, out var fieldErrors).Should().BeTrue(
            $"the automatic model-state failure must carry the {expectedField} field error");
        fieldErrors.GetArrayLength().Should().BeGreaterThan(0);
        fieldErrors.EnumerateArray().Should().OnlyContain(error => !string.IsNullOrWhiteSpace(error.GetString()));

        return raw;
    }

    [Fact]
    public async Task Login_Valid_Returns200WithTokens()
    {
        var email = UniqueEmail("login");
        await RegisterAsync(email);
        var res = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, "Str0ng!Pass1"));
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await res.Content.ReadFromJsonAsync<AuthResponse>();
        body!.AccessToken.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Login_WrongPassword_Returns401()
    {
        var email = UniqueEmail("badpass");
        await RegisterAsync(email);
        var res = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, "Wr0ng!Pass9"));
        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Login_RepeatedFailures_LocksAccount_Returns423()
    {
        var email = UniqueEmail("lockout");
        await RegisterAsync(email);
        for (var i = 0; i < 4; i++)
        {
            var res = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, "Wr0ng!Pass9"));
            res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // 5th failure trips Identity lockout (5 attempts / 15 min).
        var fifth = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, "Wr0ng!Pass9"));
        fifth.StatusCode.Should().Be((HttpStatusCode)423);

        // Even the correct password is rejected while locked.
        var locked = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, "Str0ng!Pass1"));
        locked.StatusCode.Should().Be((HttpStatusCode)423);
    }

    [Fact]
    public async Task Refresh_RotatesTokens_AndInvalidatesOld()
    {
        var first = await RegisterAsync();

        var res = await _client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(first.RefreshToken));
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        var second = await res.Content.ReadFromJsonAsync<AuthResponse>();
        second!.RefreshToken.Should().NotBe(first.RefreshToken);

        // Replaying the old token must fail (rotation / reuse detection).
        var replay = await _client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(first.RefreshToken));
        replay.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Refresh_UnknownToken_Returns401()
    {
        var res = await _client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest("not-a-real-token"));
        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Me_WithoutToken_Returns401()
    {
        var res = await _client.GetAsync("/api/auth/me");
        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Me_WithToken_Returns200()
    {
        var registered = await RegisterAsync();
        using var authed = CreateClient();
        authed.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", registered.AccessToken);

        var res = await authed.GetAsync("/api/auth/me");
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        var me = await res.Content.ReadFromJsonAsync<CurrentUserResponse>();
        me!.UserId.Should().Be(registered.UserId);
        me.Email.Should().Be(registered.Email);
    }

    [Fact]
    public async Task Login_UnknownEmail_AndWrongPassword_ReturnIdenticalProblemBodies()
    {
        var email = UniqueEmail("enumeration");
        await RegisterAsync(email);

        var unknownEmail = await _client.PostAsJsonAsync(
            "/api/auth/login", new LoginRequest(UniqueEmail("never-registered"), "Str0ng!Pass1"));
        var wrongPassword = await _client.PostAsJsonAsync(
            "/api/auth/login", new LoginRequest(email, "Wr0ng!Pass9"));

        unknownEmail.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        wrongPassword.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var unknown = JsonDocument.Parse(await unknownEmail.Content.ReadAsStringAsync());
        using var wrong = JsonDocument.Parse(await wrongPassword.Content.ReadAsStringAsync());

        // traceId/instance are request-scoped; the enumeration signal lives in code/title/detail/status.
        foreach (var property in new[] { "status", "title", "code", "detail" })
        {
            unknown.RootElement.GetProperty(property).ToString().Should().Be(
                wrong.RootElement.GetProperty(property).ToString(),
                $"an unknown email must not be distinguishable through '{property}'");
        }
    }

    [Fact]
    public async Task Register_PasswordAtPolicyBoundary_SevenCharsRejectedEightAccepted()
    {
        var seven = await _client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(UniqueEmail("boundary7"), "Ab1!xyz", null));
        seven.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var eight = await _client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(UniqueEmail("boundary8"), "Ab1!xyzw", null));
        eight.StatusCode.Should().Be(HttpStatusCode.Created);
    }
}
