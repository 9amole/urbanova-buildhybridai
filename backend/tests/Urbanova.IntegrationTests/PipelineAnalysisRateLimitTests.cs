using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Api.Analysis;
using Urbanova.Application.Auth;
using Urbanova.Domain;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Fixed-window rate limit of the durable run endpoint: 10 requests per minute per authenticated
/// subject, no queueing (own factory/database so the budget is not shared with other classes).
/// Idempotent replays consume a permit too: ten identical submissions are admitted and reuse one
/// queued job, then the 11th is the framework 429.
/// </summary>
public sealed class PipelineAnalysisRateLimitTests : IAsyncLifetime
{
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _anon = null!;
    private HttpClient _client = null!;
    private Guid _projectId;

    public async Task InitializeAsync()
    {
        _factory = await ExclusiveTestDatabase.ResetAndCreateFactoryAsync();

        _anon = _factory.CreateClient();
        using var response = await _anon.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest($"limit-{Guid.NewGuid():N}@example.com", "Str0ng!Pass1", null));
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var auth = (await response.Content.ReadFromJsonAsync<AuthResponse>())!;

        _client = _factory.CreateClient();
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var project = new Project
            {
                OwnerId = auth.UserId,
                Name = "Rate limit project",
                Status = ProjectStatus.Draft,
            };
            db.Projects.Add(project);
            await db.SaveChangesAsync();
            _projectId = project.Id;
        }
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        _anon.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Run_EleventhRequestInTheWindow_Returns429_EvenForIdempotentReplays()
    {
        var admitted = new List<HttpStatusCode>();
        var jobIds = new List<Guid>();

        for (var i = 0; i < AnalysisRateLimitPartition.PermitLimit; i++)
        {
            using var response = await SendRunAsync();
            admitted.Add(response.StatusCode);
            jobIds.Add((await ReadJobIdAsync(response)));
        }

        using var rejected = await SendRunAsync();

        // Every HTTP submission consumes a permit, including a replay of an identical active
        // request; all admitted calls create/reuse one queued job, then the framework rejects.
        admitted.Should().OnlyContain(status => status == HttpStatusCode.Accepted);
        jobIds.Should().OnlyContain(id => id == jobIds[0], "idempotent replays still consume permits");
        rejected.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);

        // Framework rejection: bodyless — OpenAPI documents no ProblemDetails body for 429, and
        // the .NET 10 rate-limiting middleware writes no Retry-After header either (confirmed by
        // this test against the running framework).
        rejected.Content.Headers.ContentType.Should().BeNull();
        (await rejected.Content.ReadAsStringAsync()).Should().BeEmpty();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.AnalysisJobs.CountAsync()).Should().Be(1);
    }

    private Task<HttpResponseMessage> SendRunAsync()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/analysis/run")
        {
            Content = new StringContent(ValidRequest(), Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation(ProjectIdHeader.HeaderName, _projectId.ToString());
        return _client.SendAsync(request);
    }

    private static async Task<Guid> ReadJobIdAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("job_id").GetGuid();
    }

    private static string ValidRequest() => """
    {
      "analysis_year": 2025,
      "analysis_month": 6,
      "site_geojson": {
        "type": "Feature",
        "properties": {
          "site_id": "SITE-EG-2024-001",
          "site_name": "New Cairo District 5",
          "governorate": "Cairo",
          "district": "New Cairo"
        },
        "geometry": {
          "type": "Polygon",
          "coordinates": [
            [
              [31.45, 30.02],
              [31.50, 30.02],
              [31.50, 30.06],
              [31.45, 30.06],
              [31.45, 30.02]
            ]
          ]
        }
      }
    }
    """;

    [Fact]
    public async Task Run_WithoutToken_Returns401_Not429()
    {
        using var response = await _anon.PostAsync(
            "/api/v1/analysis/run",
            new StringContent("{}", Encoding.UTF8, "application/json"));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized,
            "authentication runs before the limiter, so anonymous traffic is never rate-limit-partitioned");
    }
}
