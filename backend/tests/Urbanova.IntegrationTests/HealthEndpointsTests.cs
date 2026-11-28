using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>Phase 1 smoke: pipeline boots, health + diagnostics respond, errors are ProblemDetails.</summary>
public sealed class HealthFixture : IAsyncLifetime
{
    public WebApplicationFactory<Program> Factory = null!;

    public async Task InitializeAsync()
    {
        // Every integration-test host targets a verified test database (TestApp fails the
        // setup if the resolved catalog is not one of the dedicated Urbanova_Test* databases)
        // — never Urbanova_Dev. Migrate once per class instead of assuming the schema
        // exists: CI runners start with an empty LocalDB. No EnsureDeleted here: other
        // fixtures rebuild the shared scratch database as needed.
        Factory = TestApp.CreateFactory();
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync() => await Factory.DisposeAsync();
}

/// <summary>Phase 1 smoke: pipeline boots, health + diagnostics respond, errors are ProblemDetails.</summary>
public sealed class HealthEndpointsTests : IClassFixture<HealthFixture>
{
    private readonly HttpClient _client;

    public HealthEndpointsTests(HealthFixture fixture)
    {
        _client = fixture.Factory.CreateClient();
    }

    [Fact]
    public async Task Live_Returns200()
    {
        var res = await _client.GetAsync("/health/live");
        res.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Ready_Returns200()
    {
        // Readiness is transient by design: test fixtures recreate the shared scratch database,
        // and pooled connections can briefly serve a stale session afterwards. Poll briefly
        // instead of asserting a single instantaneous snapshot; a real regression still
        // fails after the window.
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        HttpStatusCode status;
        do
        {
            status = (await _client.GetAsync("/health/ready")).StatusCode;
            if (status == HttpStatusCode.OK)
                break;
            await Task.Delay(250);
        }
        while (DateTime.UtcNow < deadline);

        status.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task SystemInfo_ReturnsServiceMetadata()
    {
        var info = await _client.GetFromJsonAsync<SystemInfo>("/api/system/info");
        info.Should().NotBeNull();
        info!.Service.Should().Be("urbanova-backend");
        info.Phase.Should().StartWith("phase-");
    }

    [Fact]
    public async Task UnknownApiRoute_Anonymous_Returns401_SecureByDefault()
    {
        // Fallback policy requires auth before routing resolves: unknown /api paths
        // challenge anonymous callers instead of leaking route existence (404).
        var res = await _client.GetAsync("/api/does-not-exist");
        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private sealed record SystemInfo(string Service, string Phase, string Dotnet, string Environment, DateTimeOffset TimeUtc);
}
