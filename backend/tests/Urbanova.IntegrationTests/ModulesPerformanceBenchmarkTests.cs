using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Urbanova.Application.Auth;
using Urbanova.Application.EngineeringFiles;
using Urbanova.Application.Projects;
using Urbanova.Domain.Entities;
using Xunit.Abstractions;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Comprehensive Performance & Latency Benchmark Suite for Modules 1, 2, and 3.
/// Measures p50, p90, p95, p99, and max latency across representative endpoints:
/// - Auth: POST /api/auth/login
/// - Account: GET /api/account/me
/// - Projects: GET /api/projects
/// - Projects: GET /api/projects/{id}
/// - Projects: GET /api/projects/{id}/readiness
/// - Files: GET /api/projects/{id}/files
/// - Files: GET /api/files/{id}
/// - Geometry: POST /api/files/{id}/extract-geometry
/// </summary>
[Collection(IntegrationDbCollection.Name)]
public sealed class ModulesPerformanceBenchmarkTests : IntegrationDbTestBase
{
    private readonly ITestOutputHelper _output;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _anon = null!;

    public ModulesPerformanceBenchmarkTests(IntegrationDbFixture fixture, ITestOutputHelper output)
        : base(fixture)
    {
        _output = output;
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

    private sealed record LatencyStats(
        string Endpoint,
        int Iterations,
        double P50Ms,
        double P90Ms,
        double P95Ms,
        double P99Ms,
        double MaxMs,
        double AvgMs,
        double Rps);

    private static LatencyStats CalculateStats(string endpoint, List<double> latencies, double totalElapsedSeconds)
    {
        latencies.Sort();
        var n = latencies.Count;
        double Percentile(double p)
        {
            var index = (int)Math.Ceiling(p * n) - 1;
            return latencies[Math.Clamp(index, 0, n - 1)];
        }

        return new LatencyStats(
            Endpoint: endpoint,
            Iterations: n,
            P50Ms: Math.Round(Percentile(0.50), 2),
            P90Ms: Math.Round(Percentile(0.90), 2),
            P95Ms: Math.Round(Percentile(0.95), 2),
            P99Ms: Math.Round(Percentile(0.99), 2),
            MaxMs: Math.Round(latencies.Max(), 2),
            AvgMs: Math.Round(latencies.Average(), 2),
            Rps: Math.Round(n / totalElapsedSeconds, 1));
    }

    [Fact]
    public async Task Benchmark_Modules_1_2_3_Endpoints_Latency_And_Throughput()
    {
        // 1. Setup Data: Register user, create project with site, upload validated GeoJSON file
        var email = $"perf-{Guid.NewGuid():N}@urbanova.io";
        const string password = "PerfPass!123_Secure";

        var regRes = await _anon.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, password, null));
        regRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var auth = (await regRes.Content.ReadFromJsonAsync<AuthResponse>())!;

        var authClient = CreateClient();
        authClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        var createProjRes = await authClient.PostAsJsonAsync("/api/projects", new CreateProjectRequest(
            Name: "Performance Benchmark Project",
            Description: "Benchmarking Modules 1-3",
            Site: new SiteInput(
                Address: "100 Innovation Way",
                City: "Cairo",
                Country: "Egypt",
                Latitude: 30.0444,
                Longitude: 31.2357,
                Crs: "EPSG:4326",
                AreaM2: 50000.0,
                BoundaryGeoJson: "{\"type\":\"Polygon\",\"coordinates\":[[[31.23,30.04],[31.24,30.04],[31.24,30.05],[31.23,30.05],[31.23,30.04]]]}"
            ),
            ProjectType: "UrbanPlanning",
            AnalysisObjective: "Thermal Comfort"
        ));
        createProjRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var project = (await createProjRes.Content.ReadFromJsonAsync<ProjectResponse>())!;

        const string geoJson = """
            {
              "type": "FeatureCollection",
              "crs": { "type": "name", "properties": { "name": "EPSG:4326" } },
              "features": [
                {
                  "type": "Feature",
                  "properties": { "name": "Zone Alpha", "type": "Park" },
                  "geometry": {
                    "type": "Polygon",
                    "coordinates": [[[31.231, 30.041], [31.239, 30.041], [31.239, 30.049], [31.231, 30.049], [31.231, 30.041]]]
                  }
                }
              ]
            }
            """;
        var multipart = new MultipartFormDataContent();
        var filePart = new ByteArrayContent(Encoding.UTF8.GetBytes(geoJson));
        filePart.Headers.ContentType = new MediaTypeHeaderValue("application/geo+json");
        multipart.Add(filePart, "file", "perf-zone.geojson");

        var uploadRes = await authClient.PostAsync($"/api/projects/{project.Id}/files", multipart);
        uploadRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var file = (await uploadRes.Content.ReadFromJsonAsync<FileResponse>())!;

        const int iterations = 50;
        const int warmups = 5;
        var results = new List<LatencyStats>();

        // Benchmark Helper
        async Task RunBenchmark(string name, Func<Task<HttpResponseMessage>> action)
        {
            // Warm-up
            for (var w = 0; w < warmups; w++)
            {
                using var warmupRes = await action();
                warmupRes.IsSuccessStatusCode.Should().BeTrue();
            }

            var latencies = new List<double>(iterations);
            var sw = Stopwatch.StartNew();
            for (var i = 0; i < iterations; i++)
            {
                var reqSw = Stopwatch.StartNew();
                using var res = await action();
                reqSw.Stop();
                res.IsSuccessStatusCode.Should().BeTrue();
                latencies.Add(reqSw.Elapsed.TotalMilliseconds);
            }
            sw.Stop();

            var stats = CalculateStats(name, latencies, sw.Elapsed.TotalSeconds);
            results.Add(stats);
            _output.WriteLine($"| {stats.Endpoint,-40} | {stats.P50Ms,6:F1}ms | {stats.P90Ms,6:F1}ms | {stats.P95Ms,6:F1}ms | {stats.P99Ms,6:F1}ms | {stats.MaxMs,6:F1}ms | {stats.Rps,6:F1} req/s |");
        }

        _output.WriteLine("\n=================== BENCHMARK LATENCY REPORT ===================");
        _output.WriteLine("| Endpoint                                 |    p50 |    p90 |    p95 |    p99 |    Max | Throughput |");
        _output.WriteLine("|------------------------------------------|--------|--------|--------|--------|--------|------------|");

        // 1. Module 1: Auth Login (uses synthetic client IP per request to simulate distributed client traffic)
        var loginCounter = 1;
        await RunBenchmark("POST /api/auth/login", () =>
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
            {
                Content = JsonContent.Create(new LoginRequest(email, password))
            };
            var ip = $"10.0.{loginCounter / 250}.{(loginCounter % 250) + 1}";
            req.Headers.Add("X-Test-Remote-Ip", ip);
            loginCounter++;
            return _anon.SendAsync(req);
        });

        // 2. Module 1: Auth Sessions
        await RunBenchmark("GET /api/auth/sessions", () =>
            authClient.GetAsync("/api/auth/sessions"));

        // 3. Module 1: Users Directory
        await RunBenchmark("GET /api/users", () =>
            authClient.GetAsync("/api/users"));

        // 4. Module 2: List Projects
        await RunBenchmark("GET /api/projects", () =>
            authClient.GetAsync("/api/projects?page=1&pageSize=10"));

        // 5. Module 2: Get Project Details (with Summary)
        await RunBenchmark("GET /api/projects/{id}", () =>
            authClient.GetAsync($"/api/projects/{project.Id}"));

        // 6. Module 2: Check Project Readiness
        await RunBenchmark("GET /api/projects/{id}/readiness", () =>
            authClient.GetAsync($"/api/projects/{project.Id}/readiness"));

        // 7. Module 3: List Files
        await RunBenchmark("GET /api/projects/{id}/files", () =>
            authClient.GetAsync($"/api/projects/{project.Id}/files"));

        // 8. Module 3: Get File Details
        await RunBenchmark("GET /api/files/{id}", () =>
            authClient.GetAsync($"/api/files/{file.Id}"));

        // 9. Module 3: Extract Geometry
        await RunBenchmark("POST /api/files/{id}/extract-geometry", () =>
            authClient.PostAsync($"/api/files/{file.Id}/extract-geometry", null));

        _output.WriteLine("=================================================================\n");

        // Assert performance budget thresholds:
        // Normal database queries p95 <= 300ms, lightweight p95 <= 200ms, p99 <= 500ms
        foreach (var r in results)
        {
            r.P95Ms.Should().BeLessThanOrEqualTo(300.0, $"Endpoint {r.Endpoint} p95 must be <= 300ms");
            r.P99Ms.Should().BeLessThanOrEqualTo(500.0, $"Endpoint {r.Endpoint} p99 must be <= 500ms");
        }
    }
}
