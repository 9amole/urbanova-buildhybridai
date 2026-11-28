using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Urbanova.IntegrationTests;

/// <summary>
/// CORS contract for the Landing Page (frontend/). The page is plain static files served by
/// a separate static dev server, so browser calls to this API need the Development-only local
/// policy — while non-local origins must stay refused. Asserted over HTTP (real preflight and
/// simple requests) because that is what the browser evaluates.
/// </summary>
public sealed class CorsTests(TestAppFixture fixture) : IClassFixture<TestAppFixture>
{
    private readonly WebApplicationFactory<Program> _factory = fixture.Factory;

    [Theory]
    [InlineData("http://localhost:5500")]  // VS Code Live Server
    [InlineData("http://127.0.0.1:8000")]  // any static file server
    [InlineData("https://localhost:5173")] // bundler dev server
    public async Task LocalDevelopmentOrigin_IsAllowed(string origin)
    {
        var res = await PostLoginAsync(origin);

        res.Headers.GetValues("Access-Control-Allow-Origin").Should().ContainSingle().Which.Should().Be(origin);
    }

    [Fact]
    public async Task NonLocalOrigin_IsNotAllowed()
    {
        var res = await PostLoginAsync("https://evil.example");

        res.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
    }

    [Fact]
    public async Task ConfiguredOrigin_IsAllowed()
    {
        var res = await PostLoginAsync("https://urbanova-arch.vercel.app");

        res.Headers.GetValues("Access-Control-Allow-Origin").Should().ContainSingle()
            .Which.Should().Be("https://urbanova-arch.vercel.app");
    }

    [Fact]
    public async Task Preflight_FromUnconfiguredOrigin_IsNotAllowed()
    {
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/auth/login");
        request.Headers.Add("Origin", "https://evil.example");
        request.Headers.Add("Access-Control-Request-Method", "POST");

        var res = await _factory.CreateClient().SendAsync(request);

        res.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse(
            "the policy is an explicit allow-list, never an any-origin echo");
    }

    [Fact]
    public async Task Preflight_FromLandingPageOrigin_IsAnsweredWithoutAuthentication()
    {
        // The API requires a JWT by fallback policy; the browser sends preflights
        // anonymously, so CORS must run before authorization and answer them itself.
        // Both headers the Landing Page sends are checked: JSON bodies and the bearer token.
        foreach (var requested in new[] { "content-type", "authorization" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Options, "/api/auth/register");
            request.Headers.Add("Origin", "http://localhost:5500");
            request.Headers.Add("Access-Control-Request-Method", "POST");
            request.Headers.Add("Access-Control-Request-Headers", requested);

            var res = await _factory.CreateClient().SendAsync(request);

            res.StatusCode.Should().Be(HttpStatusCode.NoContent);
            res.Headers.GetValues("Access-Control-Allow-Origin").Should().Contain("http://localhost:5500");
            res.Headers.GetValues("Access-Control-Allow-Methods").Should().Contain("POST");
            res.Headers.GetValues("Access-Control-Allow-Headers")
                .Should().Contain(h => h.Contains(requested, StringComparison.OrdinalIgnoreCase));
        }
    }

    private async Task<HttpResponseMessage> PostLoginAsync(string origin)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login");
        request.Headers.Add("Origin", origin);
        request.Content = JsonContent.Create(new { email = "cors-probe@example.com", password = "Str0ng!Pass1" });
        return await _factory.CreateClient().SendAsync(request);
    }
}
