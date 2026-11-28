using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Application.Analysis;
using Urbanova.Application.Auth;
using Urbanova.Application.Comparison;
using Urbanova.Application.EngineeringFiles;
using Urbanova.Application.Projects;
using Urbanova.Application.Scenarios;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>Phase 8: scenario workflow over HTTP against LocalDB (requires MSSQLLocalDB).</summary>
[Collection(IntegrationDbCollection.Name)]
public sealed class ScenariosTests : IntegrationDbTestBase
{
    private const string SquareGeoJson = """
        { "type": "FeatureCollection", "features": [
          { "type": "Feature", "properties": { "name": "Lot" },
            "geometry": { "type": "Polygon",
              "coordinates": [[[0,0],[2,0],[2,2],[0,2],[0,0]]] } } ] }
        """;

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _anon = null!;

    public ScenariosTests(IntegrationDbFixture fixture) : base(fixture)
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

    private async Task<HttpClient> RegisterAsync()
    {
        var reg = await _anon.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest($"sc-{Guid.NewGuid():N}@example.com", "Str0ng!Pass1", null));
        var auth = (await reg.Content.ReadFromJsonAsync<AuthResponse>())!;
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return client;
    }

    private async Task<(Guid ProjectId, FileResponse File, AnalysisRunResponse Run)> SetupWithRunAsync(HttpClient client)
    {
        var pr = await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Sc", null, null));
        var project = (await pr.Content.ReadFromJsonAsync<ProjectResponse>())!;

        using var form = new MultipartFormDataContent
        {
            { new ByteArrayContent(Encoding.UTF8.GetBytes(SquareGeoJson)), "file", "g.geojson" },
        };
        var up = await client.PostAsync($"/api/projects/{project.Id}/files", form);
        var file = (await up.Content.ReadFromJsonAsync<FileResponse>())!;

        var an = await client.PostAsJsonAsync($"/api/projects/{project.Id}/analysis",
            new AnalyzeRequest(file.Id, new() { ["vegetationCoverPct"] = 10 }));
        var run = (await an.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        return (project.Id, file, run);
    }

    [Fact]
    public async Task CreateBaseline_FromRun_InheritsParams_AndLocks()
    {
        var client = await RegisterAsync();
        var (projectId, _, run) = await SetupWithRunAsync(client);

        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/scenarios",
            new CreateScenarioRequest("Baseline", run.RunId, null, null));
        res.StatusCode.Should().Be(HttpStatusCode.Created);

        var baseline = (await res.Content.ReadFromJsonAsync<ScenarioResponse>())!;
        baseline.Kind.Should().Be("Baseline");
        baseline.IsLocked.Should().BeTrue();
        baseline.Version.Should().Be(1);
        baseline.BaseAnalysisRunId.Should().Be(run.RunId);
        baseline.Parameters.Should().BeEquivalentTo(new Dictionary<string, double> { ["vegetationCoverPct"] = 10 });
    }

    [Fact]
    public async Task CreateSecondBaseline_Returns409_AndLeavesOriginalUntouched()
    {
        // SC FR 002 / BR 02 / SC TC 002: one project cannot have two baselines.
        var client = await RegisterAsync();
        var (projectId, _, run) = await SetupWithRunAsync(client);

        var first = await client.PostAsJsonAsync($"/api/projects/{projectId}/scenarios",
            new CreateScenarioRequest("Baseline", run.RunId, null, null));
        first.StatusCode.Should().Be(HttpStatusCode.Created);
        var baseline = (await first.Content.ReadFromJsonAsync<ScenarioResponse>())!;

        var second = await client.PostAsJsonAsync($"/api/projects/{projectId}/scenarios",
            new CreateScenarioRequest("Second baseline", null, null, null));
        second.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await second.Content.ReadAsStringAsync()).Should().Contain("BASELINE_ALREADY_EXISTS");

        var baselines = (await client.GetFromJsonAsync<ScenarioResponse[]>(
                $"/api/projects/{projectId}/scenarios"))!
            .Where(s => s.Kind == "Baseline").ToList();
        baselines.Should().ContainSingle("a rejected baseline must not replace or duplicate the original");
        baselines[0].Id.Should().Be(baseline.Id);
        baselines[0].Name.Should().Be(baseline.Name);
        baselines[0].RowVersion.Should().BeEquivalentTo(baseline.RowVersion);
        baselines[0].IsLocked.Should().BeTrue();
    }

    [Fact]
    public async Task CreateBaseline_IsProjectScoped_TwoProjectsEachGetOne()
    {
        // The invariant is per project, not global.
        var client = await RegisterAsync();
        var p1 = (await (await client.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("P1", null, null))).Content.ReadFromJsonAsync<ProjectResponse>())!;
        var p2 = (await (await client.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("P2", null, null))).Content.ReadFromJsonAsync<ProjectResponse>())!;

        var r1 = await client.PostAsJsonAsync($"/api/projects/{p1.Id}/scenarios",
            new CreateScenarioRequest("B1", null, null, null));
        var r2 = await client.PostAsJsonAsync($"/api/projects/{p2.Id}/scenarios",
            new CreateScenarioRequest("B2", null, null, null));

        r1.StatusCode.Should().Be(HttpStatusCode.Created);
        r2.StatusCode.Should().Be(HttpStatusCode.Created);
        (await client.GetFromJsonAsync<ScenarioResponse[]>($"/api/projects/{p1.Id}/scenarios"))
            .Should().ContainSingle();
        (await client.GetFromJsonAsync<ScenarioResponse[]>($"/api/projects/{p2.Id}/scenarios"))
            .Should().ContainSingle();
    }

    [Fact]
    public async Task CreateAlternative_Inherits_AndMerges()
    {
        var client = await RegisterAsync();
        var (projectId, _, run) = await SetupWithRunAsync(client);
        var bl = await client.PostAsJsonAsync($"/api/projects/{projectId}/scenarios",
            new CreateScenarioRequest("Baseline", run.RunId, null, null));
        var baseline = (await bl.Content.ReadFromJsonAsync<ScenarioResponse>())!;

        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/scenarios",
            new CreateScenarioRequest("Green", null, baseline.Id, new() { ["vegetationCoverPct"] = 80 }));
        res.StatusCode.Should().Be(HttpStatusCode.Created);

        var alt = (await res.Content.ReadFromJsonAsync<ScenarioResponse>())!;
        alt.Kind.Should().Be("Alternative");
        alt.IsLocked.Should().BeFalse();
        alt.ParentScenarioId.Should().Be(baseline.Id);
        alt.Parameters["vegetationCoverPct"].Should().Be(80);

        // Creating the alternative must not disturb the baseline.
        var baselineAfter = (await client.GetFromJsonAsync<ScenarioResponse>(
            $"/api/scenarios/{baseline.Id}"))!;
        baselineAfter.Kind.Should().Be("Baseline");
        baselineAfter.IsLocked.Should().BeTrue();
        baselineAfter.RowVersion.Should().BeEquivalentTo(baseline.RowVersion);
    }

    [Fact]
    public async Task CreateAlternative_WithParentAndRun_MergesAllLayers()
    {
        // Regression: a supplied BaseAnalysisRunId was stored but its params were dropped
        // for alternatives. Merge order: parent → run → request wins.
        var client = await RegisterAsync();
        var (projectId, file, run) = await SetupWithRunAndFileAsync(client);

        var run2Res = await client.PostAsJsonAsync($"/api/projects/{projectId}/analysis",
            new AnalyzeRequest(file.Id, new() { ["albedo"] = 0.5 }));
        var run2 = (await run2Res.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;

        var bl = await client.PostAsJsonAsync($"/api/projects/{projectId}/scenarios",
            new CreateScenarioRequest("Baseline", run.RunId, null, null)); // params {veg: 10}
        var baseline = (await bl.Content.ReadFromJsonAsync<ScenarioResponse>())!;

        var al = await client.PostAsJsonAsync($"/api/projects/{projectId}/scenarios",
            new CreateScenarioRequest("Alt", run2.RunId, baseline.Id, new() { ["shadingPct"] = 5 }));
        al.StatusCode.Should().Be(HttpStatusCode.Created);
        var alt = (await al.Content.ReadFromJsonAsync<ScenarioResponse>())!;
        alt.Parameters.Should().BeEquivalentTo(new Dictionary<string, double>
        {
            ["vegetationCoverPct"] = 10, // parent
            ["albedo"] = 0.5,            // linked run (was silently dropped)
            ["shadingPct"] = 5,          // request wins
        });
        alt.BaseAnalysisRunId.Should().Be(run2.RunId);
    }

    private async Task<(Guid ProjectId, FileResponse File, AnalysisRunResponse Run)> SetupWithRunAndFileAsync(
        HttpClient client)
    {
        var pr = await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest("ScM", null, null));
        var project = (await pr.Content.ReadFromJsonAsync<ProjectResponse>())!;

        using var form = new MultipartFormDataContent
        {
            { new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(SquareGeoJson)), "file", "g.geojson" },
        };
        var up = await client.PostAsync($"/api/projects/{project.Id}/files", form);
        var file = (await up.Content.ReadFromJsonAsync<FileResponse>())!;

        var an = await client.PostAsJsonAsync($"/api/projects/{project.Id}/analysis",
            new AnalyzeRequest(file.Id, new() { ["vegetationCoverPct"] = 10 }));
        var run = (await an.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        return (project.Id, file, run);
    }

    [Fact]
    public async Task UpdateBaseline_Returns409_Locked()
    {
        var client = await RegisterAsync();
        var (projectId, _, run) = await SetupWithRunAsync(client);
        var bl = await client.PostAsJsonAsync($"/api/projects/{projectId}/scenarios",
            new CreateScenarioRequest("Baseline", run.RunId, null, null));
        var baseline = (await bl.Content.ReadFromJsonAsync<ScenarioResponse>())!;

        var res = await client.PutAsJsonAsync($"/api/scenarios/{baseline.Id}",
            new UpdateScenarioRequest("Renamed", null, baseline.RowVersion));
        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await res.Content.ReadAsStringAsync()).Should().Contain("SCENARIO_LOCKED");
    }

    [Fact]
    public async Task UpdateAlternative_BumpsVersion_StaleRowVersion_Conflicts()
    {
        var client = await RegisterAsync();
        var (projectId, _, _) = await SetupWithRunAsync(client);
        var bl = await client.PostAsJsonAsync($"/api/projects/{projectId}/scenarios",
            new CreateScenarioRequest("Baseline", null, null, new() { ["albedo"] = 0.4 }));
        var baseline = (await bl.Content.ReadFromJsonAsync<ScenarioResponse>())!;
        var al = await client.PostAsJsonAsync($"/api/projects/{projectId}/scenarios",
            new CreateScenarioRequest("Alt", null, baseline.Id, null));
        var alt = (await al.Content.ReadFromJsonAsync<ScenarioResponse>())!;

        var first = await client.PutAsJsonAsync($"/api/scenarios/{alt.Id}",
            new UpdateScenarioRequest("Alt-2", new() { ["albedo"] = 0.6 }, alt.RowVersion));
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = (await first.Content.ReadFromJsonAsync<ScenarioResponse>())!;
        updated.Version.Should().Be(2);
        updated.Parameters["albedo"].Should().Be(0.6);

        var stale = await client.PutAsJsonAsync($"/api/scenarios/{alt.Id}",
            new UpdateScenarioRequest("Alt-3", null, alt.RowVersion));
        stale.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Update_TooManyParameters_Returns400()
    {
        var client = await RegisterAsync();
        var (projectId, _, _) = await SetupWithRunAsync(client);
        var bl = await client.PostAsJsonAsync($"/api/projects/{projectId}/scenarios",
            new CreateScenarioRequest("Baseline", null, null, null));
        var baseline = (await bl.Content.ReadFromJsonAsync<ScenarioResponse>())!;
        var al = await client.PostAsJsonAsync($"/api/projects/{projectId}/scenarios",
            new CreateScenarioRequest("Alt", null, baseline.Id, null));
        var alt = (await al.Content.ReadFromJsonAsync<ScenarioResponse>())!;

        var res = await client.PutAsJsonAsync($"/api/scenarios/{alt.Id}",
            new UpdateScenarioRequest(null, new()
            {
                ["vegetationCoverPct"] = 10, ["albedo"] = 0.5, ["shadingPct"] = 10, ["extra"] = 1,
            }, alt.RowVersion));
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.Content.ReadAsStringAsync()).Should().Contain("TOO_MANY_SCENARIO_PARAMETERS");
    }

    [Fact]
    public async Task Analyze_StaleStoredParams_Returns400_Not500()
    {
        // Stored params can go stale relative to config (key disallowed after the fact).
        var client = await RegisterAsync();
        var pr = await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Stale", null, null));
        var project = (await pr.Content.ReadFromJsonAsync<ProjectResponse>())!;
        Guid scenarioId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var scenario = new Urbanova.Domain.Entities.Scenario
            {
                ProjectId = project.Id, Kind = Urbanova.Domain.ScenarioKind.Alternative,
                Name = "Stale", ParametersJson = """{"retired_param": 1}""",
            };
            db.Scenarios.Add(scenario);
            await db.SaveChangesAsync();
            scenarioId = scenario.Id;
        }

        var res = await client.PostAsJsonAsync($"/api/scenarios/{scenarioId}/analyze",
            new AnalyzeScenarioRequest(null));
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.Content.ReadAsStringAsync()).Should().Contain("UNSUPPORTED_SCENARIO_PARAMETER");
    }

    [Fact]
    public async Task Update_UnsupportedParameter_Returns400()
    {
        var client = await RegisterAsync();
        var (projectId, _, _) = await SetupWithRunAsync(client);
        var bl = await client.PostAsJsonAsync($"/api/projects/{projectId}/scenarios",
            new CreateScenarioRequest("Baseline", null, null, null));
        var baseline = (await bl.Content.ReadFromJsonAsync<ScenarioResponse>())!;
        var al = await client.PostAsJsonAsync($"/api/projects/{projectId}/scenarios",
            new CreateScenarioRequest("Alt", null, baseline.Id, null));
        var alt = (await al.Content.ReadFromJsonAsync<ScenarioResponse>())!;

        var res = await client.PutAsJsonAsync($"/api/scenarios/{alt.Id}",
            new UpdateScenarioRequest(null, new() { ["building_orientation"] = 45 }, alt.RowVersion));
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.Content.ReadAsStringAsync()).Should().Contain("UNSUPPORTED_SCENARIO_PARAMETER");
    }

    [Fact]
    public async Task AnalyzeAlternative_UsesScenarioParams_Replay_IsIdempotent()
    {
        var client = await RegisterAsync();
        var (projectId, _, run) = await SetupWithRunAsync(client);
        var bl = await client.PostAsJsonAsync($"/api/projects/{projectId}/scenarios",
            new CreateScenarioRequest("Baseline", run.RunId, null, null));
        var baseline = (await bl.Content.ReadFromJsonAsync<ScenarioResponse>())!;
        var al = await client.PostAsJsonAsync($"/api/projects/{projectId}/scenarios",
            new CreateScenarioRequest("Green", null, baseline.Id, new() { ["vegetationCoverPct"] = 100 }));
        var alt = (await al.Content.ReadFromJsonAsync<ScenarioResponse>())!;

        var first = await client.PostAsJsonAsync($"/api/scenarios/{alt.Id}/analyze",
            new AnalyzeScenarioRequest(null));
        first.StatusCode.Should().Be(HttpStatusCode.Created);
        var altRun = (await first.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        altRun.ScenarioId.Should().Be(alt.Id);
        altRun.Values.Single().Value.Should().BeApproximately(27.0, 1e-9);
        altRun.Values.Single().Classification.Should().Be("Acceptable");

        var second = await client.PostAsJsonAsync($"/api/scenarios/{alt.Id}/analyze",
            new AnalyzeScenarioRequest(null));
        second.StatusCode.Should().Be(HttpStatusCode.OK);
        (await second.Content.ReadFromJsonAsync<AnalysisRunResponse>())!.RunId.Should().Be(altRun.RunId);
    }

    [Fact]
    public async Task Analyze_WithoutBaselineFile_Returns422()
    {
        var client = await RegisterAsync();
        var pr = await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Sc2", null, null));
        var project = (await pr.Content.ReadFromJsonAsync<ProjectResponse>())!;
        var bl = await client.PostAsJsonAsync($"/api/projects/{project.Id}/scenarios",
            new CreateScenarioRequest("Baseline", null, null, null));

        var res = await client.PostAsJsonAsync(
            $"/api/scenarios/{(await bl.Content.ReadFromJsonAsync<ScenarioResponse>())!.Id}/analyze",
            new AnalyzeScenarioRequest(null));
        res.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task CrossOwner_Returns403_Missing_Returns404()
    {
        var alice = await RegisterAsync();
        var bob = await RegisterAsync();
        var (projectId, _, _) = await SetupWithRunAsync(alice);
        var bl = await alice.PostAsJsonAsync($"/api/projects/{projectId}/scenarios",
            new CreateScenarioRequest("Baseline", null, null, null));
        var baseline = (await bl.Content.ReadFromJsonAsync<ScenarioResponse>())!;

        (await bob.GetAsync($"/api/scenarios/{baseline.Id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var bobCreate = await bob.PostAsJsonAsync($"/api/projects/{projectId}/scenarios",
            new CreateScenarioRequest("X", null, null, null));
        bobCreate.StatusCode.Should().Be(HttpStatusCode.Forbidden,
            "authorization runs before the baseline invariant, so existence never leaks as a 409");
        (await bobCreate.Content.ReadAsStringAsync()).Should().NotContain("BASELINE_ALREADY_EXISTS");
        (await alice.GetFromJsonAsync<ScenarioResponse[]>($"/api/projects/{projectId}/scenarios"))!
            .Count(s => s.Kind == "Baseline").Should().Be(1,
            "an unauthorized request must not create another baseline");
        (await alice.GetAsync($"/api/scenarios/{Guid.NewGuid()}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ConcurrentBaselineCreation_OneWins_OneGets409_AndOneRowRemains()
    {
        // Deterministic race: request A holds the project row lock and parks before its
        // duplicate check; request B issues the same lock read and cannot proceed until A
        // commits. Without the project-row serialization both would insert a baseline.
        var gate = new BaselineProjectLockGate();
        await using var gated = TestApp.CreateFactory(configureTestServices: services =>
            // EF composes configuration actions, so this adds the test interceptor to the
            // already-configured guarded context without changing its connection string.
            services.AddDbContext<AppDbContext>(o => o.AddInterceptors(gate)));

        using var anon = gated.CreateClient();
        var reg = await anon.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest($"race-{Guid.NewGuid():N}@example.com", "Str0ng!Pass1", null));
        var auth = (await reg.Content.ReadFromJsonAsync<AuthResponse>())!;
        using var client = gated.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        var pr = await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Race", null, null));
        var project = (await pr.Content.ReadFromJsonAsync<ProjectResponse>())!;

        var firstTask = client.PostAsJsonAsync($"/api/projects/{project.Id}/scenarios",
            new CreateScenarioRequest("Baseline-A", null, null, null));
        await gate.FirstLockAcquired.WaitAsync(TimeSpan.FromSeconds(15));

        var secondTask = client.PostAsJsonAsync($"/api/projects/{project.Id}/scenarios",
            new CreateScenarioRequest("Baseline-B", null, null, null));
        await gate.SecondLockRequested.WaitAsync(TimeSpan.FromSeconds(15));

        gate.Release();

        using var first = await firstTask;
        using var second = await secondTask;

        first.StatusCode.Should().Be(HttpStatusCode.Created);
        second.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await second.Content.ReadAsStringAsync()).Should().Contain("BASELINE_ALREADY_EXISTS");

        var winner = (await first.Content.ReadFromJsonAsync<ScenarioResponse>())!;

        using (var scope = gated.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var baselines = await db.Scenarios.AsNoTracking()
                .Where(s => s.ProjectId == project.Id
                    && s.Kind == Urbanova.Domain.ScenarioKind.Baseline)
                .ToListAsync();
            baselines.Should().ContainSingle("the loser must not insert a duplicate row");
            baselines[0].Id.Should().Be(winner.Id);
            baselines[0].Name.Should().Be("Baseline-A");
            baselines[0].RowVersion.Should().BeEquivalentTo(winner.RowVersion,
                "the losing request must not modify the winning baseline");
        }

        (await client.GetFromJsonAsync<ScenarioResponse[]>($"/api/projects/{project.Id}/scenarios"))
            .Should().ContainSingle();
    }

    private async Task<(Guid ProjectId, ScenarioResponse Baseline, ScenarioResponse Alternative, AnalysisRunResponse Run)>
        SetupAnalyzedAlternativeAsync(HttpClient client, Dictionary<string, double>? alternativeParameters = null)
    {
        var (projectId, _, run) = await SetupWithRunAsync(client);
        var bl = await client.PostAsJsonAsync($"/api/projects/{projectId}/scenarios",
            new CreateScenarioRequest("Baseline", run.RunId, null, null));
        var baseline = (await bl.Content.ReadFromJsonAsync<ScenarioResponse>())!;
        var al = await client.PostAsJsonAsync($"/api/projects/{projectId}/scenarios",
            new CreateScenarioRequest("Green", null, baseline.Id,
                alternativeParameters ?? new() { ["vegetationCoverPct"] = 100 }));
        var alternative = (await al.Content.ReadFromJsonAsync<ScenarioResponse>())!;

        var ar = await client.PostAsJsonAsync($"/api/scenarios/{alternative.Id}/analyze",
            new AnalyzeScenarioRequest(null));
        ar.StatusCode.Should().Be(HttpStatusCode.Created);
        var altRun = (await ar.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        return (projectId, baseline, alternative, altRun);
    }

    private async Task<Urbanova.Domain.Entities.AnalysisRun> LoadRunAsync(Guid runId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.AnalysisRuns.AsNoTracking().Include(r => r.Result).SingleAsync(r => r.Id == runId);
    }

    [Fact]
    public async Task Update_NameOnly_PreservesRunCurrentness_AndComparisonEligibility()
    {
        // SC FR 004 / SC FR 011: metadata-only changes must not invalidate analysis evidence.
        var client = await RegisterAsync();
        var (projectId, baseline, alternative, run) = await SetupAnalyzedAlternativeAsync(client);

        var res = await client.PutAsJsonAsync($"/api/scenarios/{alternative.Id}",
            new UpdateScenarioRequest("Green renamed", null, alternative.RowVersion));
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = (await res.Content.ReadFromJsonAsync<ScenarioResponse>())!;
        updated.Name.Should().Be("Green renamed");
        updated.Parameters.Should().BeEquivalentTo(alternative.Parameters);

        var storedRun = await LoadRunAsync(run.RunId);
        storedRun.IsCurrent.Should().BeTrue();
        storedRun.Result.Should().NotBeNull();

        (await client.GetAsync(
            $"/api/projects/{projectId}/comparison?baselineId={baseline.Id}&alternativeId={alternative.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Update_ChangedParameters_MarksPriorSuccessfulRunStale_KeepsHistory()
    {
        // SC FR 011 / BR 07: genuine input change makes prior results not-current, but the
        // historical run and result records remain intact and unchanged.
        var client = await RegisterAsync();
        var (_, _, alternative, run) = await SetupAnalyzedAlternativeAsync(client);
        var before = await LoadRunAsync(run.RunId);
        var valuesBefore = before.Result!.ValuesJson;

        var res = await client.PutAsJsonAsync($"/api/scenarios/{alternative.Id}",
            new UpdateScenarioRequest(null, new() { ["vegetationCoverPct"] = 50 }, alternative.RowVersion));
        res.StatusCode.Should().Be(HttpStatusCode.OK);

        var after = await LoadRunAsync(run.RunId);
        after.IsCurrent.Should().BeFalse();
        after.Result.Should().NotBeNull();
        after.Result!.ValuesJson.Should().Be(valuesBefore);
        after.CompletedAt.Should().Be(before.CompletedAt);
    }

    [Fact]
    public async Task Update_IdenticalParameters_DifferentOrder_DoesNotMarkRunStale()
    {
        // SC FR 011: semantic equality, not raw JSON text/property order.
        var client = await RegisterAsync();
        var (_, _, alternative, run) = await SetupAnalyzedAlternativeAsync(client,
            new() { ["vegetationCoverPct"] = 100, ["albedo"] = 0.5 });

        var res = await client.PutAsJsonAsync($"/api/scenarios/{alternative.Id}",
            new UpdateScenarioRequest(null,
                new() { ["albedo"] = 0.5, ["vegetationCoverPct"] = 100 }, alternative.RowVersion));
        res.StatusCode.Should().Be(HttpStatusCode.OK);

        (await LoadRunAsync(run.RunId)).IsCurrent.Should().BeTrue();
    }

    [Fact]
    public async Task Update_RemovedParameter_MarksPriorSuccessfulRunStale()
    {
        // SC FR 011: key-set change (removal) is a genuine input change.
        var client = await RegisterAsync();
        var (_, _, alternative, run) = await SetupAnalyzedAlternativeAsync(client,
            new() { ["vegetationCoverPct"] = 100, ["albedo"] = 0.5 });

        var res = await client.PutAsJsonAsync($"/api/scenarios/{alternative.Id}",
            new UpdateScenarioRequest(null, new() { ["vegetationCoverPct"] = 100 }, alternative.RowVersion));
        res.StatusCode.Should().Be(HttpStatusCode.OK);

        (await LoadRunAsync(run.RunId)).IsCurrent.Should().BeFalse();
        (await res.Content.ReadFromJsonAsync<ScenarioResponse>())!.Parameters.Should()
            .BeEquivalentTo(new Dictionary<string, double> { ["vegetationCoverPct"] = 100 });
    }

    [Fact]
    public async Task Reanalysis_AfterParameterChange_MakesNewRunCurrent_AndKeepsOldHistorical()
    {
        // SC FR 008 / SC FR 011: a result becomes current only after successful execution.
        var client = await RegisterAsync();
        var (projectId, baseline, alternative, oldRun) = await SetupAnalyzedAlternativeAsync(client);

        var upd = await client.PutAsJsonAsync($"/api/scenarios/{alternative.Id}",
            new UpdateScenarioRequest(null, new() { ["vegetationCoverPct"] = 50 }, alternative.RowVersion));
        upd.StatusCode.Should().Be(HttpStatusCode.OK);

        var reanalysis = await client.PostAsJsonAsync($"/api/scenarios/{alternative.Id}/analyze",
            new AnalyzeScenarioRequest(null));
        reanalysis.StatusCode.Should().Be(HttpStatusCode.Created);
        var newRun = (await reanalysis.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        newRun.RunId.Should().NotBe(oldRun.RunId);
        newRun.IsCurrent.Should().BeTrue();

        var oldStored = await LoadRunAsync(oldRun.RunId);
        oldStored.IsCurrent.Should().BeFalse();
        oldStored.Result.Should().NotBeNull();

        var comparison = await client.GetFromJsonAsync<ComparisonResponse>(
            $"/api/projects/{projectId}/comparison?baselineId={baseline.Id}&alternativeId={alternative.Id}");
        comparison!.Alternative.RunId.Should().Be(newRun.RunId);
        comparison.Alternative.RunId.Should().NotBe(oldRun.RunId);
    }

    [Fact]
    public async Task FailedRun_IsNotSelected_WhenPriorSuccessfulRunIsStale()
    {
        // SC FR 011 / BR 06 / SC TC 028: failed runs are never successful numeric evidence,
        // and a prior success stays historical but not current after a parameter change.
        // The failed run is seeded directly through the test DbContext to exercise comparison
        // selection; it is NOT produced by a real analysis execution (Module 5 composition is
        // intentionally left untouched).
        var client = await RegisterAsync();
        var (projectId, baseline, alternative, previousRun) = await SetupAnalyzedAlternativeAsync(client);

        var upd = await client.PutAsJsonAsync($"/api/scenarios/{alternative.Id}",
            new UpdateScenarioRequest(null, new() { ["vegetationCoverPct"] = 50 }, alternative.RowVersion));
        upd.StatusCode.Should().Be(HttpStatusCode.OK);

        var failedRunId = Guid.NewGuid();
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.AnalysisRuns.Add(new Urbanova.Domain.Entities.AnalysisRun
            {
                Id = failedRunId,
                ProjectId = projectId,
                ScenarioId = alternative.Id,
                EngineName = "HeatV01",
                EngineVersion = "test",
                ConfigVersion = "test",
                ConfigSnapshotJson = "{}",
                InputSnapshotJson = """{"parameters":{"vegetationCoverPct":50}}""",
                InputHash = new string('f', 64),
                Status = Urbanova.Domain.AnalysisStatus.Failed,
                ErrorCode = "ANALYSIS_FAILED",
                StartedAt = DateTimeOffset.UtcNow,
                CompletedAt = DateTimeOffset.UtcNow,
                IsCurrent = true,
            });
            await db.SaveChangesAsync();
        }

        var previousStored = await LoadRunAsync(previousRun.RunId);
        previousStored.IsCurrent.Should().BeFalse();
        previousStored.Result.Should().NotBeNull();
        (await LoadRunAsync(failedRunId)).Status.Should().Be(Urbanova.Domain.AnalysisStatus.Failed);

        var comparison = await client.GetAsync(
            $"/api/projects/{projectId}/comparison?baselineId={baseline.Id}&alternativeId={alternative.Id}");
        comparison.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await comparison.Content.ReadAsStringAsync();
        body.Should().Contain("no successful current analysis matching its current input state");
        body.Should().NotContain("environmentalDelta");
        body.Should().NotContain(failedRunId.ToString());
    }

    [Fact]
    public async Task List_IsProjectScoped()
    {
        var client = await RegisterAsync();
        var (projectId, _, _) = await SetupWithRunAsync(client);
        await client.PostAsJsonAsync($"/api/projects/{projectId}/scenarios",
            new CreateScenarioRequest("B", null, null, null));

        var list = await client.GetFromJsonAsync<ScenarioResponse[]>($"/api/projects/{projectId}/scenarios");
        list.Should().HaveCount(1);

        var pr = await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Other", null, null));
        var other = (await pr.Content.ReadFromJsonAsync<ProjectResponse>())!;
        (await client.GetFromJsonAsync<ScenarioResponse[]>($"/api/projects/{other.Id}/scenarios")).Should().BeEmpty();
    }
}

/// <summary>
/// Coordinates the baseline-creation race deterministically: the first request's project lock
/// read is parked AFTER the lock is acquired, and the second request's identical lock read is
/// observed BEFORE the first is released. If the project-row serialization were removed, both
/// requests would clear the duplicate check and insert. Registered only by the race test's host.
/// </summary>
internal sealed class BaselineProjectLockGate : DbCommandInterceptor
{
    private readonly TaskCompletionSource _firstLockAcquired =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _secondLockRequested =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _release =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _lockReads;
    private int _paused;

    public Task FirstLockAcquired => _firstLockAcquired.Task;

    public Task SecondLockRequested => _secondLockRequested.Task;

    public void Release() => _release.TrySetResult();

    private static bool IsProjectLockRead(DbCommand command) =>
        command.CommandText.Contains("Projects", StringComparison.Ordinal)
        && command.CommandText.Contains("UPDLOCK", StringComparison.Ordinal);

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        if (IsProjectLockRead(command) && Interlocked.Increment(ref _lockReads) == 2)
            _secondLockRequested.TrySetResult();

        return ValueTask.FromResult(result);
    }

    public override async ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken cancellationToken = default)
    {
        if (IsProjectLockRead(command) && Interlocked.CompareExchange(ref _paused, 1, 0) == 0)
        {
            _firstLockAcquired.TrySetResult();
            await _release.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
        }

        return result;
    }
}
