using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Application.Analysis;
using Urbanova.Application.Auth;
using Urbanova.Application.EngineeringFiles;
using Urbanova.Application.Projects;
using Urbanova.Application.Scenarios;
using Urbanova.Domain;
using Urbanova.Domain.Analysis;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Module 5 lifecycle regression suite for stale successful analysis runs.
/// <para>
/// A successful run that has been invalidated (<see cref="AnalysisRun.IsCurrent"/> = false) is
/// historical evidence and must never satisfy a new request for the same logical inputs.
/// Only a successful, current run is reusable; recovery must create a new current run while the
/// stale row keeps its original snapshot/result history.
/// </para>
/// </summary>
[Collection(IntegrationDbCollection.Name)]
public sealed class AnalysisRunRecoveryTests : IntegrationDbTestBase
{
    private const string SquareGeoJson = """
        { "type": "FeatureCollection", "features": [
          { "type": "Feature", "properties": { "name": "Lot" },
            "geometry": { "type": "Polygon",
              "coordinates": [[[0,0],[2,0],[2,2],[0,2],[0,0]]] } } ] }
        """;

    private HttpClient _anon = null!;

    public AnalysisRunRecoveryTests(IntegrationDbFixture fixture) : base(fixture)
    {
    }

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        _anon = CreateClient();
    }

    public override async Task DisposeAsync()
    {
        _anon.Dispose();
        await base.DisposeAsync();
    }

    private async Task<(HttpClient Client, Guid ProjectId, FileResponse File)> SetupAsync(
        WebApplicationFactory<Program>? host = null)
    {
        // A derived test host owns a different ephemeral development JWT key, so tests that
        // replace services register and authenticate through that same host.
        var anon = host is null ? _anon : host.CreateClient();
        var reg = await anon.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest($"m5r-{Guid.NewGuid():N}@example.com", "Str0ng!Pass1", null));
        reg.StatusCode.Should().Be(HttpStatusCode.Created);
        var auth = (await reg.Content.ReadFromJsonAsync<AuthResponse>())!;

        var client = host is null ? CreateClient() : host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        var site = new SiteInput("Recovery Site", 24.7136, 46.6753, null, "EPSG:4326", null);
        var projectResponse = await client.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Recovery Project", "Module 5 stale-run recovery", site));
        projectResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var project = (await projectResponse.Content.ReadFromJsonAsync<ProjectResponse>())!;

        using var form = new MultipartFormDataContent
        {
            { new ByteArrayContent(Encoding.UTF8.GetBytes(SquareGeoJson)), "file", "lot.geojson" },
        };
        var upload = await client.PostAsync($"/api/projects/{project.Id}/files", form);
        upload.StatusCode.Should().Be(HttpStatusCode.Created);
        var file = (await upload.Content.ReadFromJsonAsync<FileResponse>())!;

        return (client, project.Id, file);
    }

    private static Task<HttpResponseMessage> AnalyzeAsync(
        HttpClient client, Guid projectId, Guid fileId) =>
        client.PostAsJsonAsync($"/api/projects/{projectId}/analysis",
            new AnalyzeRequest(fileId, new() { ["vegetationCoverPct"] = 20.0 }));

    private async Task<AnalysisRun> LoadRunAsync(Guid runId)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.AnalysisRuns.AsNoTracking().Include(r => r.Result)
            .SingleAsync(r => r.Id == runId);
    }

    private async Task<AnalysisRun[]> LoadProjectRunsAsync(Guid projectId)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.AnalysisRuns.AsNoTracking().Include(r => r.Result)
            .Where(r => r.ProjectId == projectId)
            .OrderBy(r => r.CreatedAt)
            .ToArrayAsync();
    }

    /// <summary>Uses the supported project lifecycle: a site change invalidates current runs.</summary>
    private static async Task InvalidateBySiteChangeAsync(
        HttpClient client, Guid projectId, double latitude)
    {
        var project = (await (await client.GetAsync($"/api/projects/{projectId}"))
            .Content.ReadFromJsonAsync<ProjectResponse>())!;

        var update = await client.PutAsJsonAsync($"/api/projects/{projectId}",
            new UpdateProjectRequest(
                project.Name,
                project.Description,
                null,
                new SiteInput("Moved Site", latitude, 46.6753, null, "EPSG:4326", null),
                project.RowVersion));
        update.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CurrentSuccessfulRun_IdenticalRequest_IsReusedWithoutDuplicate()
    {
        var (client, projectId, file) = await SetupAsync();

        var first = await AnalyzeAsync(client, projectId, file.Id);
        first.StatusCode.Should().Be(HttpStatusCode.Created);
        var run = (await first.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        run.IsCurrent.Should().BeTrue();

        var replay = await AnalyzeAsync(client, projectId, file.Id);
        replay.StatusCode.Should().Be(HttpStatusCode.OK);
        var replayed = (await replay.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;

        replayed.RunId.Should().Be(run.RunId);
        replayed.IsCurrent.Should().BeTrue();

        var rows = await LoadProjectRunsAsync(projectId);
        rows.Should().ContainSingle();
        rows.Count(r => r.Status == AnalysisStatus.Succeeded && r.IsCurrent).Should().Be(1);
    }

    [Fact]
    public async Task StaleSuccessfulRun_IsNotReused_RecoveryCreatesNewCurrentRun_AndPreservesHistory()
    {
        var (client, projectId, file) = await SetupAsync();

        var first = await AnalyzeAsync(client, projectId, file.Id);
        first.StatusCode.Should().Be(HttpStatusCode.Created);
        var original = (await first.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        var originalRow = await LoadRunAsync(original.RunId);
        originalRow.IsCurrent.Should().BeTrue();

        // Supported invalidation lifecycle: a site change makes current successful runs stale.
        await InvalidateBySiteChangeAsync(client, projectId, 24.7500);

        var stale = await LoadRunAsync(original.RunId);
        stale.IsCurrent.Should().BeFalse("the supported invalidation path must mark the run stale");
        stale.Status.Should().Be(AnalysisStatus.Succeeded);

        // Retry identical logical inputs: the stale success must not be returned as current.
        var retry = await AnalyzeAsync(client, projectId, file.Id);
        retry.StatusCode.Should().Be(HttpStatusCode.Created,
            "recovery must execute a new analysis run instead of replaying a stale success");
        var recovered = (await retry.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;

        recovered.RunId.Should().NotBe(original.RunId);
        recovered.IsCurrent.Should().BeTrue();
        recovered.Status.Should().Be(AnalysisStatus.Succeeded.ToString());
        recovered.InputHash.Should().Be(original.InputHash, "the logical input identity is unchanged");

        // The historical run keeps its exact snapshot, result and timestamps.
        var staleAfter = await LoadRunAsync(original.RunId);
        staleAfter.Status.Should().Be(AnalysisStatus.Succeeded);
        staleAfter.IsCurrent.Should().BeFalse();
        staleAfter.CompletedAt.Should().Be(stale.CompletedAt);
        staleAfter.CreatedAt.Should().Be(stale.CreatedAt);
        staleAfter.InputSnapshotJson.Should().Be(stale.InputSnapshotJson);
        staleAfter.ConfigSnapshotJson.Should().Be(stale.ConfigSnapshotJson);
        staleAfter.Result.Should().NotBeNull();
        staleAfter.Result!.Id.Should().Be(stale.Result!.Id);
        staleAfter.Result.ValuesJson.Should().Be(stale.Result.ValuesJson);
        staleAfter.Result.ClassificationSummaryJson.Should().Be(stale.Result.ClassificationSummaryJson);
        staleAfter.Result.ThermalZonesJson.Should().Be(stale.Result.ThermalZonesJson);

        var rows = await LoadProjectRunsAsync(projectId);
        rows.Should().HaveCount(2);
        rows.Count(r => r.Status == AnalysisStatus.Succeeded && r.IsCurrent).Should().Be(1,
            "at most one current successful run may exist for the identity");
        rows.Count(r => r.Status == AnalysisStatus.Succeeded && !r.IsCurrent).Should().Be(1);

        // The run list still exposes both the historical and the recovered run.
        var listed = (await client.GetFromJsonAsync<IReadOnlyList<AnalysisRunResponse>>(
            $"/api/projects/{projectId}/analysis"))!;
        listed.Should().HaveCount(2);
        listed.Count(r => r.IsCurrent).Should().Be(1);
        listed.Should().Contain(r => r.RunId == original.RunId && !r.IsCurrent);
        listed.Should().Contain(r => r.RunId == recovered.RunId && r.IsCurrent);
    }

    [Fact]
    public async Task AfterRecovery_SubsequentIdenticalRequest_ReusesTheNewCurrentRun()
    {
        var (client, projectId, file) = await SetupAsync();

        var original = (await (await AnalyzeAsync(client, projectId, file.Id))
            .Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        await InvalidateBySiteChangeAsync(client, projectId, 24.7500);

        var recovered = (await (await AnalyzeAsync(client, projectId, file.Id))
            .Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        recovered.RunId.Should().NotBe(original.RunId);

        var replay = await AnalyzeAsync(client, projectId, file.Id);
        replay.StatusCode.Should().Be(HttpStatusCode.OK);
        var replayed = (await replay.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;

        replayed.RunId.Should().Be(recovered.RunId);
        replayed.IsCurrent.Should().BeTrue();

        var rows = await LoadProjectRunsAsync(projectId);
        rows.Should().HaveCount(2, "the recovered run must be reused, not duplicated");
        rows.Count(r => r.Status == AnalysisStatus.Succeeded && r.IsCurrent).Should().Be(1);
    }

    [Fact]
    public async Task RepeatedInvalidationCycles_AllowEachRecovery_WithExactlyOneCurrentSuccess()
    {
        var (client, projectId, file) = await SetupAsync();

        var run1 = (await (await AnalyzeAsync(client, projectId, file.Id))
            .Content.ReadFromJsonAsync<AnalysisRunResponse>())!;

        await InvalidateBySiteChangeAsync(client, projectId, 24.7500);
        var run2 = (await (await AnalyzeAsync(client, projectId, file.Id))
            .Content.ReadFromJsonAsync<AnalysisRunResponse>())!;

        await InvalidateBySiteChangeAsync(client, projectId, 24.7600);
        var run3 = (await (await AnalyzeAsync(client, projectId, file.Id))
            .Content.ReadFromJsonAsync<AnalysisRunResponse>())!;

        new[] { run1.RunId, run2.RunId, run3.RunId }.Distinct().Should().HaveCount(3);

        var rows = await LoadProjectRunsAsync(projectId);
        rows.Should().HaveCount(3);
        rows.Count(r => r.Status == AnalysisStatus.Succeeded && r.IsCurrent).Should().Be(1);
        rows.Count(r => r.Status == AnalysisStatus.Succeeded && !r.IsCurrent).Should().Be(2);

        rows.Single(r => r.IsCurrent).Id.Should().Be(run3.RunId);
        rows.Where(r => !r.IsCurrent).Select(r => r.Id)
            .Should().BeEquivalentTo([run1.RunId, run2.RunId]);
        rows.Should().OnlyContain(r => r.Result != null,
            "historical stale runs keep their result/snapshot evidence");

        // The newest recovery is reusable; the older stale successes are never revived.
        var replay = await AnalyzeAsync(client, projectId, file.Id);
        replay.StatusCode.Should().Be(HttpStatusCode.OK);
        (await replay.Content.ReadFromJsonAsync<AnalysisRunResponse>())!.RunId.Should().Be(run3.RunId);
    }

    [Fact]
    public async Task FailedRun_IsNotReusedAsSuccess_AndRetryStillExecutes()
    {
        var flakyEngine = new FailOnceEngine();
        using var factory = Factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
                services.AddSingleton<IEnvironmentalAnalysisEngine>(flakyEngine));
        });

        var (flakyClient, projectId, file) = await SetupAsync(factory);

        var failed = await AnalyzeAsync(flakyClient, projectId, file.Id);
        failed.StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        var retried = await AnalyzeAsync(flakyClient, projectId, file.Id);
        retried.StatusCode.Should().Be(HttpStatusCode.Created);
        var recovered = (await retried.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        recovered.Status.Should().Be(AnalysisStatus.Succeeded.ToString());
        recovered.IsCurrent.Should().BeTrue();

        var rows = await LoadProjectRunsAsync(projectId);
        rows.Should().HaveCount(2);
        var failedRow = rows.Single(r => r.Status == AnalysisStatus.Failed);
        failedRow.IsCurrent.Should().BeFalse();
        failedRow.Result.Should().BeNull();
        rows.Single(r => r.Status == AnalysisStatus.Succeeded).Id.Should().Be(recovered.RunId);
        failedRow.InputHash.Should().Be(recovered.InputHash,
            "the retry used the same logical identity as the failed attempt");
    }

    [Fact]
    public async Task ConcurrentRetries_AfterInvalidation_ProduceAtMostOneCurrentSuccess()
    {
        var barrier = new BarrierEngine();
        using var factory = Factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
                services.AddSingleton<IEnvironmentalAnalysisEngine>(barrier));
        });

        var (client, projectId, file) = await SetupAsync(factory);

        var original = (await (await AnalyzeAsync(client, projectId, file.Id))
            .Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        await InvalidateBySiteChangeAsync(client, projectId, 24.7500);

        using var client1 = factory.CreateClient();
        using var client2 = factory.CreateClient();
        client1.DefaultRequestHeaders.Authorization = client.DefaultRequestHeaders.Authorization;
        client2.DefaultRequestHeaders.Authorization = client.DefaultRequestHeaders.Authorization;

        // Both requests pass deduplication, then the engine barrier releases them together so
        // the insert race is deterministic rather than timing-dependent.
        barrier.Arm();
        var responses = await Task.WhenAll(
            AnalyzeAsync(client1, projectId, file.Id),
            AnalyzeAsync(client2, projectId, file.Id));

        responses.Should().OnlyContain(r =>
            r.StatusCode == HttpStatusCode.Created || r.StatusCode == HttpStatusCode.OK);
        responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1,
            "one request inserts the new current run");
        responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1,
            "the losing request must replay the verified current winner");
        barrier.Arrivals.Should().Be(2,
            "both requests must have passed deduplication before either inserted");

        var runs = await Task.WhenAll(responses.Select(r =>
            r.Content.ReadFromJsonAsync<AnalysisRunResponse>()));
        runs.Select(r => r!.RunId).Distinct().Should().ContainSingle(
            "the unique constraint must resolve the race to one current successful run");

        var rows = await LoadProjectRunsAsync(projectId);
        rows.Should().HaveCount(2);
        rows.Count(r => r.Status == AnalysisStatus.Succeeded && r.IsCurrent).Should().Be(1);
        rows.Single(r => r.IsCurrent).Id.Should().Be(runs[0]!.RunId);
        rows.Single(r => !r.IsCurrent).Id.Should().Be(original.RunId);
    }

    [Fact]
    public async Task ScenarioRun_InvalidatedBySupportedSiteChange_Recovers_AndPreservesHistory()
    {
        var (client, projectId, file) = await SetupAsync();

        var baseRun = (await (await AnalyzeAsync(client, projectId, file.Id))
            .Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        baseRun.IsCurrent.Should().BeTrue();

        var baselineResponse = await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/scenarios",
            new CreateScenarioRequest("Baseline", baseRun.RunId, null, null));
        baselineResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var baseline = (await baselineResponse.Content.ReadFromJsonAsync<ScenarioResponse>())!;

        var alternativeResponse = await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/scenarios",
            new CreateScenarioRequest("Alternative", null, baseline.Id,
                new() { ["vegetationCoverPct"] = 35.0 }));
        alternativeResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var alternative =
            (await alternativeResponse.Content.ReadFromJsonAsync<ScenarioResponse>())!;

        var firstResponse = await client.PostAsJsonAsync(
            $"/api/scenarios/{alternative.Id}/analyze", new AnalyzeScenarioRequest(null));
        firstResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var original = (await firstResponse.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        original.ScenarioId.Should().Be(alternative.Id);
        original.IsCurrent.Should().BeTrue();
        var originalRow = await LoadRunAsync(original.RunId);

        // Supported invalidation lifecycle: a site change makes current successful runs stale,
        // including scenario runs, without changing the scenario's logical parameters.
        await InvalidateBySiteChangeAsync(client, projectId, 24.7500);

        var stale = await LoadRunAsync(original.RunId);
        stale.Status.Should().Be(AnalysisStatus.Succeeded);
        stale.IsCurrent.Should().BeFalse(
            "the supported project/site lifecycle must mark scenario runs stale too");

        // Retry identical logical scenario inputs: the stale success must not be replayed.
        var retryResponse = await client.PostAsJsonAsync(
            $"/api/scenarios/{alternative.Id}/analyze", new AnalyzeScenarioRequest(null));
        retryResponse.StatusCode.Should().Be(HttpStatusCode.Created,
            "recovery must create a new current scenario run instead of replaying a stale success");
        var recovered = (await retryResponse.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;

        recovered.RunId.Should().NotBe(original.RunId);
        recovered.ScenarioId.Should().Be(alternative.Id);
        recovered.IsCurrent.Should().BeTrue();
        recovered.Status.Should().Be(AnalysisStatus.Succeeded.ToString());
        recovered.InputHash.Should().Be(original.InputHash,
            "the scenario logical input identity is unchanged by a site move");

        // The historical scenario run keeps its exact snapshot and result.
        var staleAfter = await LoadRunAsync(original.RunId);
        staleAfter.Status.Should().Be(AnalysisStatus.Succeeded);
        staleAfter.IsCurrent.Should().BeFalse();
        staleAfter.InputSnapshotJson.Should().Be(originalRow.InputSnapshotJson);
        staleAfter.ConfigSnapshotJson.Should().Be(originalRow.ConfigSnapshotJson);
        staleAfter.Result.Should().NotBeNull();
        staleAfter.Result!.Id.Should().Be(originalRow.Result!.Id);
        staleAfter.Result.ValuesJson.Should().Be(originalRow.Result.ValuesJson);

        var scenarioRows = (await LoadProjectRunsAsync(projectId))
            .Where(r => r.ScenarioId == alternative.Id)
            .ToArray();
        scenarioRows.Should().HaveCount(2);
        scenarioRows.Count(r => r.Status == AnalysisStatus.Succeeded && r.IsCurrent)
            .Should().Be(1, "only one current successful scenario result may exist");
        scenarioRows.Single(r => r.IsCurrent).Id.Should().Be(recovered.RunId);

        // A subsequent identical scenario request reuses the recovered current run.
        var replayResponse = await client.PostAsJsonAsync(
            $"/api/scenarios/{alternative.Id}/analyze", new AnalyzeScenarioRequest(null));
        replayResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        (await replayResponse.Content.ReadFromJsonAsync<AnalysisRunResponse>())!.RunId
            .Should().Be(recovered.RunId);
    }

    [Fact]
    public async Task UniqueIndex_OnSqlServer_AllowsHistoricalStaleSuccess_ButOnlyOneCurrentSuccess()
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        TestApp.AssertResolvedTestDatabase(db, TestApp.TestDatabase);

        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync();

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT i.is_unique, i.has_filter, i.filter_definition
                FROM sys.indexes AS i
                WHERE i.object_id = OBJECT_ID(N'dbo.AnalysisRuns')
                  AND i.name = N'IX_AnalysisRuns_ProjectId_InputHash';
                """;

            await using var reader = await command.ExecuteReaderAsync();
            (await reader.ReadAsync()).Should().BeTrue("the deduplication index must exist");

            reader.GetBoolean(0).Should().BeTrue("the index must enforce uniqueness");
            reader.GetBoolean(1).Should().BeTrue("uniqueness applies to a filtered subset of rows");
            NormalizeFilter(reader.GetString(2)).Should().Be(
                "[Status]=(2)AND[IsCurrent]=(1)",
                "only current successful runs are constrained; historical rows are excluded");
        }

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT c.name
                FROM sys.indexes AS i
                JOIN sys.index_columns AS ic
                  ON ic.object_id = i.object_id AND ic.index_id = i.index_id
                JOIN sys.columns AS c
                  ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                WHERE i.object_id = OBJECT_ID(N'dbo.AnalysisRuns')
                  AND i.name = N'IX_AnalysisRuns_ProjectId_InputHash'
                ORDER BY ic.key_ordinal;
                """;

            var columns = new List<string>();
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                columns.Add(reader.GetString(0));

            columns.Should().Equal(new[] { "ProjectId", "InputHash" },
                "the identity key is exactly (ProjectId, InputHash)");
        }
    }

    /// <summary>
    /// SQL Server stores the filter in a normalized form (<c>([Status]=(2) AND [IsCurrent]=(1))</c>).
    /// Collapse whitespace and outer parentheses so the assertion is exact about the predicate
    /// rather than merely checking that the words appear.
    /// </summary>
    private static string NormalizeFilter(string filter)
    {
        var compact = System.Text.RegularExpressions.Regex.Replace(filter, @"\s+", string.Empty);
        while (compact.Length > 1 && compact[0] == '(' && compact[^1] == ')')
            compact = compact[1..^1];
        return compact;
    }

    private static EngineAnalysisResult FixedResult(AnalysisInput input) =>
        new("LandSurfaceTempProxy", "Celsius",
            input.Geometry.Polygons
                .Select((polygon, index) => new RawAreaValue(index, polygon.Area, 32.0))
                .ToList(),
            "test-baseline", IsEstimated: true);

    /// <summary>Fails the first execution; every later execution succeeds.</summary>
    private sealed class FailOnceEngine : IEnvironmentalAnalysisEngine
    {
        private int _calls;

        public string EngineName => "HeatV01";
        public string EngineVersion => "0.1.0-mvp";

        public Task<EngineAnalysisResult> AnalyzeAsync(AnalysisInput input, CancellationToken ct = default)
        {
            if (Interlocked.Increment(ref _calls) == 1)
                throw new AnalysisException("ANALYSIS_TEST_FAILURE", "Simulated first-call failure.");

            return Task.FromResult(FixedResult(input));
        }
    }

    /// <summary>
    /// Releases two concurrent executions only once both have passed the deduplication lookup,
    /// forcing the database uniqueness race deterministically. Disarmed for the setup run.
    /// </summary>
    private sealed class BarrierEngine : IEnvironmentalAnalysisEngine
    {
        private readonly TaskCompletionSource _bothArrived =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrived;
        private volatile bool _armed;

        public string EngineName => "HeatV01";
        public string EngineVersion => "0.1.0-mvp";
        public int Arrivals => Volatile.Read(ref _arrived);

        public void Arm() => _armed = true;

        public async Task<EngineAnalysisResult> AnalyzeAsync(
            AnalysisInput input, CancellationToken ct = default)
        {
            if (!_armed)
                return FixedResult(input);

            if (Interlocked.Increment(ref _arrived) == 2)
                _bothArrived.TrySetResult();

            await _bothArrived.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
            return FixedResult(input);
        }
    }
}
