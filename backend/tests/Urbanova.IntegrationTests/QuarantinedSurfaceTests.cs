using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Urbanova.IntegrationTests;

/// <summary>
/// PR-1A: every legacy integration surface is disabled by default and answers 404 before
/// authentication or any outbound call, is absent from OpenAPI, and does not disturb the
/// product routes that remain part of Release 1.
/// </summary>
public sealed class QuarantinedSurfaceTests(TestAppFixture fixture) : IClassFixture<TestAppFixture>
{
    private readonly WebApplicationFactory<Program> _factory = fixture.Factory;

    [Theory]
    [InlineData("GET", "/api/ai/meta")]
    [InlineData("POST", "/api/ai/analysis-runs/any/ask")]
    [InlineData("GET", "/api/detective/catalog")]
    [InlineData("POST", "/api/detective/trend")]
    [InlineData("POST", "/api/detective/map")]
    [InlineData("GET", "/api/detective/validation")]
    [InlineData("GET", "/api/workflow-public/meta")]
    [InlineData("POST", "/api/workflow-public/detective/suggest")]
    [InlineData("GET", "/api/workflow-ui/index.html")]
    [InlineData("GET", "/api/workflow/projects")]
    [InlineData("POST", "/api/projects/00000000-0000-0000-0000-000000000001/scientific/sync")]
    public async Task QuarantinedRoute_ReturnsNotFound(string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST")
            request.Content = new StringContent("{}", Encoding.UTF8, "application/json");

        var response = await _factory.CreateClient().SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound,
            "a disabled surface must be indistinguishable from a route that does not exist");
        response.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
    }

    [Fact]
    public async Task OpenApi_DoesNotAdvertiseQuarantinedRoutes()
    {
        var body = await _factory.CreateClient().GetStringAsync("/swagger/v1/swagger.json");

        using var document = JsonDocument.Parse(body);
        var paths = document.RootElement.GetProperty("paths").EnumerateObject()
            .Select(property => property.Name)
            .ToArray();

        paths.Should().NotContain(path =>
            path.StartsWith("/api/ai", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/api/detective", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/api/workflow", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ProductRoutes_RemainReachable()
    {
        using var client = _factory.CreateClient();

        (await client.GetAsync("/health/live")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Anonymous auth surface still exists (400/401, never 404).
        using var login = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        var loginResponse = await client.SendAsync(login);
        loginResponse.StatusCode.Should().NotBe(HttpStatusCode.NotFound);

        // Protected product surfaces still exist and still require authentication.
        var projectId = Guid.NewGuid();
        var routes = new (string Method, string Path)[]
        {
            ("GET", "/api/projects"),
            ("GET", $"/api/projects/{projectId}/analysis"),
            ("POST", $"/api/projects/{projectId}/reports"),
            ("GET", $"/api/projects/{projectId}/comparison"),
            ("GET", $"/api/projects/{projectId}/scenarios"),
            ("GET", $"/api/projects/{projectId}/recommendations"),
            ("GET", $"/api/projects/{projectId}/feedback"),
            ("GET", "/api/settings"),
            ("GET", $"/api/analysis/{Guid.NewGuid()}"),
            ("GET", $"/api/v1/analysis/status/{Guid.NewGuid()}"),
        };

        foreach (var (method, path) in routes)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), path);
            if (method == "POST")
                request.Content = new StringContent("{}", Encoding.UTF8, "application/json");

            var response = await client.SendAsync(request);
            response.StatusCode.Should().Be(HttpStatusCode.Unauthorized,
                $"{method} {path} must remain an authenticated product route, not a quarantined one");
        }
    }
}
