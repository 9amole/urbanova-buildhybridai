using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Application.Auth;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// VULN-001: anonymous auth endpoints are rate-limited per IP (own factory so the
/// fixed-window budget is not shared with other test classes).
/// </summary>
public sealed class AuthRateLimitTests : IAsyncLifetime
{
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _factory = await ExclusiveTestDatabase.ResetAndCreateFactoryAsync();
        _client = _factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Register_BurstBeyondLimit_Returns429()
    {
        HttpStatusCode? last = null;
        for (var i = 0; i < 11; i++)
        {
            var res = await _client.PostAsJsonAsync("/api/auth/register",
                new RegisterRequest($"rl-{Guid.NewGuid():N}@example.com", "Str0ng!Pass1", null));
            last = res.StatusCode;
            res.Dispose();
        }

        last.Should().Be(HttpStatusCode.TooManyRequests);
    }
}
