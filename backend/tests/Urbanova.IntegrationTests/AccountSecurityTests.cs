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
/// Account-security surface of Phase 3 auth that <see cref="AuthTests"/> does not cover:
/// change-password lifecycle and active-session management, including the cross-user
/// revocation (IDOR) boundary. Runs over HTTP against LocalDB; each test rebuilds
/// Urbanova_Test through migrations and TestApp verifies the resolved database.
/// </summary>
[Collection(IntegrationDbCollection.Name)]
public sealed class AccountSecurityTests : IntegrationDbTestBase
{
    private const string Password = "Str0ng!Pass1";
    private const string NewPassword = "N3w!Passw0rd";

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _anon = null!;

    public AccountSecurityTests(IntegrationDbFixture fixture) : base(fixture)
    {
    }

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        _factory = Factory;
        _anon = CreateClient();
    }

    public override async Task DisposeAsync()
    {
        _anon.Dispose();
        await base.DisposeAsync();
    }

    private static string UniqueEmail(string prefix) => $"{prefix}-{Guid.NewGuid():N}@example.com";

    private HttpClient ClientFor(string accessToken)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    private async Task<(AuthResponse Auth, HttpClient Client)> RegisterAsync(string? email = null)
    {
        email ??= UniqueEmail("account");
        var res = await _anon.PostAsJsonAsync(
            "/api/auth/register", new RegisterRequest(email, Password, "Account Test"));
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var auth = (await res.Content.ReadFromJsonAsync<AuthResponse>())!;
        return (auth, ClientFor(auth.AccessToken));
    }

    private async Task<AuthResponse> LoginAsync(string email, string password)
    {
        var res = await _anon.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await res.Content.ReadFromJsonAsync<AuthResponse>())!;
    }

    private Task<HttpResponseMessage> RefreshAsync(string refreshToken) =>
        _anon.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(refreshToken));

    private static Task<HttpResponseMessage> PostChangePasswordAsync(
        HttpClient client, string current, string next) =>
        client.PostAsJsonAsync(
            "/api/auth/change-password", new ChangePasswordRequest(current, next, next));

    /// <summary>
    /// Resolves the session row that backs a specific refresh token, so revocation tests
    /// never depend on list ordering or the IsCurrent heuristic.
    /// </summary>
    private async Task<Guid> SessionIdForAsync(string refreshToken)
    {
        using var scope = _factory.Services.CreateScope();
        var tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var hash = tokens.HashRefreshToken(refreshToken);
        return await db.RefreshTokens
            .Where(r => r.TokenHash == hash)
            .Select(r => r.Id)
            .SingleAsync();
    }

    [Fact]
    public async Task ChangePassword_Valid_Returns200_AndReplacesOldPassword()
    {
        var email = UniqueEmail("change-ok");
        var (_, client) = await RegisterAsync(email);

        var res = await PostChangePasswordAsync(client, Password, NewPassword);
        res.StatusCode.Should().Be(HttpStatusCode.OK);

        var oldPassword = await _anon.PostAsJsonAsync(
            "/api/auth/login", new LoginRequest(email, Password));
        oldPassword.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var newPassword = await _anon.PostAsJsonAsync(
            "/api/auth/login", new LoginRequest(email, NewPassword));
        newPassword.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ChangePassword_RevokesPreviouslyIssuedRefreshTokens()
    {
        var (first, client) = await RegisterAsync();
        var second = await LoginAsync(first.Email, Password);

        (await PostChangePasswordAsync(client, Password, NewPassword))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        (await RefreshAsync(first.RefreshToken)).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);
        (await RefreshAsync(second.RefreshToken)).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ChangePassword_WrongCurrentPassword_Returns400_AndKeepsOldPassword()
    {
        var email = UniqueEmail("change-wrong");
        var (_, client) = await RegisterAsync(email);

        var res = await PostChangePasswordAsync(client, "Wr0ng!Pass9", NewPassword);
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var problem = await res.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("code").GetString().Should().Be("INVALID_CURRENT_PASSWORD");

        // The rejected attempt must not have applied the new password.
        await LoginAsync(email, Password);
    }

    [Fact]
    public async Task ChangePassword_NewEqualsCurrent_Returns400ValidationProblem()
    {
        var (_, client) = await RegisterAsync();

        var res = await PostChangePasswordAsync(client, Password, Password);
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        res.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");

        var problem = await res.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("title").GetString().Should().Be("VALIDATION_FAILED");
        problem.GetProperty("errors").TryGetProperty("NewPassword", out var fieldErrors)
            .Should().BeTrue();
        fieldErrors.GetArrayLength().Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task ChangePassword_WithoutToken_Returns401()
    {
        var res = await PostChangePasswordAsync(_anon, Password, NewPassword);
        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Sessions_List_ReturnsOnlyCallerSessions()
    {
        var (alice, aliceClient) = await RegisterAsync();
        await LoginAsync(alice.Email, Password); // second Alice session
        var (_, bobClient) = await RegisterAsync();

        var aliceSessions = await aliceClient.GetFromJsonAsync<List<UserSessionResponse>>(
            "/api/auth/sessions");
        var bobSessions = await bobClient.GetFromJsonAsync<List<UserSessionResponse>>(
            "/api/auth/sessions");

        aliceSessions.Should().HaveCount(2);
        bobSessions.Should().ContainSingle();
        aliceSessions!.Select(s => s.Id).Should().NotIntersectWith(bobSessions!.Select(s => s.Id));
    }

    [Fact]
    public async Task Sessions_RevokeForeignSession_DoesNotRevokeVictimToken()
    {
        var (bob, bobClient) = await RegisterAsync();
        var bobSessions = await bobClient.GetFromJsonAsync<List<UserSessionResponse>>(
            "/api/auth/sessions");
        var (_, aliceClient) = await RegisterAsync();

        // Revocation is idempotent, so a foreign id is accepted as a no-op. The security
        // invariant is that Bob's token keeps working: the delete is scoped by UserId.
        var revoke = await aliceClient.PostAsync(
            $"/api/auth/sessions/{bobSessions![0].Id}/revoke", null);
        revoke.StatusCode.Should().Be(HttpStatusCode.OK);

        (await RefreshAsync(bob.RefreshToken)).StatusCode.Should().Be(
            HttpStatusCode.OK,
            "a foreign session id must never revoke another user's refresh token");
    }

    [Fact]
    public async Task Sessions_RevokeOwnSession_InvalidatesOnlyThatToken()
    {
        var (first, client) = await RegisterAsync();
        var second = await LoginAsync(first.Email, Password);
        var secondSessionId = await SessionIdForAsync(second.RefreshToken);

        var revoke = await client.PostAsync(
            $"/api/auth/sessions/{secondSessionId}/revoke", null);
        revoke.StatusCode.Should().Be(HttpStatusCode.OK);

        (await RefreshAsync(second.RefreshToken)).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);
        (await RefreshAsync(first.RefreshToken)).StatusCode
            .Should().Be(HttpStatusCode.OK, "only the named session may be revoked");
    }

    [Fact]
    public async Task Sessions_RevokeOthers_KeepsTheCallersOwnSessionAndRevokesTheRest()
    {
        var (first, client) = await RegisterAsync();
        var current = await LoginAsync(first.Email, Password);

        var res = await client.PostAsync("/api/auth/sessions/revoke-others", null);
        res.StatusCode.Should().Be(HttpStatusCode.OK);

        var remaining = await client.GetFromJsonAsync<List<UserSessionResponse>>(
            "/api/auth/sessions");
        remaining.Should().ContainSingle();
        remaining!.Single().IsCurrent.Should().BeTrue();
        remaining.Single().Id.Should().Be(await SessionIdForAsync(first.RefreshToken));

        (await RefreshAsync(first.RefreshToken)).StatusCode.Should().Be(
            HttpStatusCode.OK,
            "'Sign out all other sessions' must keep the caller's sid session alive");
        (await RefreshAsync(current.RefreshToken)).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized,
                "a newer sign-in is an 'other' session from the caller's point of view");
    }

    [Fact]
    public async Task Logout_InvalidatesAccessTokenAndRefreshToken()
    {
        var (auth, client) = await RegisterAsync();

        (await client.PostAsync("/api/auth/logout", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await client.GetAsync("/api/auth/me")).StatusCode.Should().Be(
            HttpStatusCode.Unauthorized,
            "the access token is bound to the revoked session, so it cannot be reused");
        (await RefreshAsync(auth.RefreshToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Logout_EndsOnlyTheCallersSession()
    {
        var (first, client) = await RegisterAsync();
        var other = await LoginAsync(first.Email, Password);
        using var otherClient = ClientFor(other.AccessToken);

        (await client.PostAsync("/api/auth/logout", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await client.GetAsync("/api/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await otherClient.GetAsync("/api/auth/me")).StatusCode.Should().Be(
            HttpStatusCode.OK,
            "a different device session must survive this logout");
        (await RefreshAsync(other.RefreshToken)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Sessions_WithoutToken_Returns401()
    {
        (await _anon.GetAsync("/api/auth/sessions")).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);
        (await _anon.PostAsync($"/api/auth/sessions/{Guid.NewGuid()}/revoke", null)).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);
        (await _anon.PostAsync("/api/auth/sessions/revoke-others", null)).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Me_WithTamperedToken_Returns401()
    {
        var (auth, client) = await RegisterAsync();

        var parts = auth.AccessToken.Split('.');
        var signature = parts[2].ToCharArray();
        var middle = signature.Length / 2;
        signature[middle] = signature[middle] == 'A' ? 'B' : 'A';
        parts[2] = new string(signature);

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", string.Join('.', parts));

        (await client.GetAsync("/api/auth/me")).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Me_AfterAccountDeletion_Returns401()
    {
        var (auth, client) = await RegisterAsync();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var identity = await db.Users.SingleAsync(u => u.Id == auth.UserId);
            db.Users.Remove(identity);
            await db.SaveChangesAsync();
        }

        (await client.GetAsync("/api/auth/me")).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized,
                "live session validation rejects a token whose account no longer exists");
    }
}

