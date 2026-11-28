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
using Urbanova.Application.Comparison;
using Urbanova.Application.EngineeringFiles;
using Urbanova.Application.Projects;
using Urbanova.Application.Scenarios;
using Urbanova.Domain;
using Urbanova.Infrastructure.Analysis;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>Phase 9: comparison over HTTP against LocalDB (requires MSSQLLocalDB).</summary>
[Collection(IntegrationDbCollection.Name)]
public sealed class ComparisonTests : IntegrationDbTestBase
{
    private const string SquareGeoJson = """
        { "type": "FeatureCollection", "features": [
          { "type": "Feature", "properties": { "name": "Lot" },
            "geometry": { "type": "Polygon",
              "coordinates": [[[0,0],[2,0],[2,2],[0,2],[0,0]]] } } ] }
        """;

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _anon = null!;

    public ComparisonTests(IntegrationDbFixture fixture) : base(fixture)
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
            new RegisterRequest($"cp-{Guid.NewGuid():N}@example.com", "Str0ng!Pass1", null));
        var auth = (await reg.Content.ReadFromJsonAsync<AuthResponse>())!;
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return client;
    }

    private async Task<(Guid ProjectId, ScenarioResponse Baseline, ScenarioResponse Alternative)> SetupPairAsync(
        HttpClient client, double baselineVeg = 10, double altVeg = 100, bool analyzeAlternative = true)
    {
        var pr = await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Cp", null, null));
        var project = (await pr.Content.ReadFromJsonAsync<ProjectResponse>())!;

        using var form = new MultipartFormDataContent
        {
            { new ByteArrayContent(Encoding.UTF8.GetBytes(SquareGeoJson)), "file", "g.geojson" },
        };
        var up = await client.PostAsync($"/api/projects/{project.Id}/files", form);
        var file = (await up.Content.ReadFromJsonAsync<FileResponse>())!;

        var an = await client.PostAsJsonAsync($"/api/projects/{project.Id}/analysis",
            new AnalyzeRequest(file.Id, new() { ["vegetationCoverPct"] = baselineVeg }));
        var run = (await an.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;

        var bl = await client.PostAsJsonAsync($"/api/projects/{project.Id}/scenarios",
            new CreateScenarioRequest("Baseline", run.RunId, null, null));
        var baseline = (await bl.Content.ReadFromJsonAsync<ScenarioResponse>())!;

        var al = await client.PostAsJsonAsync($"/api/projects/{project.Id}/scenarios",
            new CreateScenarioRequest("Green", null, baseline.Id, new() { ["vegetationCoverPct"] = altVeg }));
        var alternative = (await al.Content.ReadFromJsonAsync<ScenarioResponse>())!;

        if (analyzeAlternative)
        {
            var ar = await client.PostAsJsonAsync($"/api/scenarios/{alternative.Id}/analyze",
                new AnalyzeScenarioRequest(null));
            ar.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        return (project.Id, baseline, alternative);
    }

    private async Task<Guid> RunIdForScenarioAsync(Guid scenarioId)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.AnalysisRuns
            .Where(r => r.ScenarioId == scenarioId && r.Status == AnalysisStatus.Succeeded)
            .OrderByDescending(r => r.CompletedAt)
            .ThenByDescending(r => r.CreatedAt)
            .Select(r => r.Id)
            .FirstAsync();
    }

    private async Task SetStoredValuesAsync(Guid runId, string valuesJson)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var result = await db.AnalysisResults.SingleAsync(r => r.AnalysisRunId == runId);
        result.ValuesJson = valuesJson;
        await db.SaveChangesAsync();
    }

    private async Task RemoveStoredResultAsync(Guid runId)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var result = await db.AnalysisResults.SingleAsync(r => r.AnalysisRunId == runId);
        db.AnalysisResults.Remove(result);
        await db.SaveChangesAsync();
    }

    private Task<HttpResponseMessage> CompareAsync(
        HttpClient client, Guid projectId, Guid baselineId, Guid alternativeId) =>
        client.GetAsync(
            $"/api/projects/{projectId}/comparison?baselineId={baselineId}&alternativeId={alternativeId}");

    [Fact]
    public async Task Compare_ReturnsDeltas_AndTradeoffs()
    {
        var client = await RegisterAsync();
        var (projectId, baseline, alternative) = await SetupPairAsync(client);

        var res = await client.GetAsync(
            $"/api/projects/{projectId}/comparison?baselineId={baseline.Id}&alternativeId={alternative.Id}");
        res.StatusCode.Should().Be(HttpStatusCode.OK);

        var cmp = (await res.Content.ReadFromJsonAsync<ComparisonResponse>())!;
        cmp.Baseline.ScenarioId.Should().Be(baseline.Id);
        cmp.Alternative.ScenarioId.Should().Be(alternative.Id);
        cmp.Baseline.RunId.Should().NotBe(cmp.Alternative.RunId);
        // The alternative inherited the baseline reference for lineage, but comparison
        // must use the alternative's own successful run.
        baseline.BaseAnalysisRunId.Should().NotBeNull();
        alternative.BaseAnalysisRunId.Should().Be(baseline.BaseAnalysisRunId);
        cmp.Alternative.RunId.Should().NotBe(baseline.BaseAnalysisRunId!.Value);
        cmp.WhatChanged.Should().ContainSingle()
            .Which.Should().Be(new ParameterChangeDto("vegetationCoverPct", 10, 100));
        cmp.Environmental.Areas.Should().ContainSingle();
        cmp.Environmental.Areas[0].BaselineValue.Should().BeApproximately(31.5, 1e-9);
        cmp.Environmental.Areas[0].AlternativeValue.Should().BeApproximately(27.0, 1e-9);
        cmp.Environmental.Areas[0].Delta.Should().BeApproximately(-4.5, 1e-9);
        cmp.Environmental.Areas[0].Improved.Should().BeTrue();
        cmp.Environmental.MeanDelta.Should().BeApproximately(-4.5, 1e-9);
        cmp.Environmental.ImprovedClassTransitions.Should().Be(1);
        cmp.Cost.Status.Should().Be("Unavailable");
        cmp.Feasibility.Status.Should().Be("Unavailable");
        cmp.Feasibility.Reason.Should().NotBeNullOrWhiteSpace();
        cmp.Tradeoffs.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Compare_MissingAnalysisResult_RowFailsClosed_WithoutDelta()
    {
        // SC FR 015 / SC TC 013: a succeeded run without a stored result is not evidence.
        var client = await RegisterAsync();
        var (projectId, baseline, alternative) = await SetupPairAsync(client);
        var alternativeRunId = await RunIdForScenarioAsync(alternative.Id);
        await RemoveStoredResultAsync(alternativeRunId);

        var res = await CompareAsync(client, projectId, baseline.Id, alternative.Id);

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await res.Content.ReadAsStringAsync();
        body.Should().Contain("INVALID_COMPARISON");
        body.Should().NotContain("environmentalDelta");
        body.Should().NotContain("meanBaseline");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("not-json")]
    [InlineData("[{\"polygonIndex\":0}]")]
    [InlineData("[{\"polygonIndex\":0,\"area\":4,\"value\":36}]")]
    [InlineData("[{\"polygonIndex\":0,\"area\":4,\"value\":36,\"classification\":\" \"}]")]
    [InlineData("[{\"polygonIndex\":0,\"area\":4,\"value\":1e1000,\"classification\":\"Moderate\"}]")]
    public async Task Compare_UnusableAlternativeResultPayload_ReturnsInvalidComparison_NotZeroOr500(
        string payload)
    {
        // SC FR 015 / BR 09 / SC TC 013: missing, empty, malformed, or non-finite result
        // values must never become a successful zero-valued comparison or an HTTP 500.
        var client = await RegisterAsync();
        var (projectId, baseline, alternative) = await SetupPairAsync(client);
        var alternativeRunId = await RunIdForScenarioAsync(alternative.Id);
        await SetStoredValuesAsync(alternativeRunId, payload);

        var res = await CompareAsync(client, projectId, baseline.Id, alternative.Id);

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await res.Content.ReadAsStringAsync();
        body.Should().Contain("INVALID_COMPARISON");
        body.Should().Contain("unusable analysis result payload");
        body.Should().NotContain("environmentalDelta");
        body.Should().NotContain("meanBaseline");
    }

    [Fact]
    public async Task Compare_UnusableBaselineResultPayload_ReturnsInvalidComparison()
    {
        // Both comparison sides use the strict reader; the linked baseline run is no exception.
        var client = await RegisterAsync();
        var (projectId, baseline, alternative) = await SetupPairAsync(client);
        baseline.BaseAnalysisRunId.Should().NotBeNull();
        await SetStoredValuesAsync(baseline.BaseAnalysisRunId!.Value, "[]");

        var res = await CompareAsync(client, projectId, baseline.Id, alternative.Id);

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await res.Content.ReadAsStringAsync();
        body.Should().Contain("INVALID_COMPARISON");
        body.Should().Contain("Baseline scenario");
        body.Should().Contain("unusable analysis result payload");
        body.Should().NotContain("environmentalDelta");
    }

    [Fact]
    public async Task Compare_EmptyArraysOnBothSides_ReturnsInvalidComparison()
    {
        var client = await RegisterAsync();
        var (projectId, baseline, alternative) = await SetupPairAsync(client);
        baseline.BaseAnalysisRunId.Should().NotBeNull();
        await SetStoredValuesAsync(baseline.BaseAnalysisRunId!.Value, "[]");
        await SetStoredValuesAsync(await RunIdForScenarioAsync(alternative.Id), "[]");

        var res = await CompareAsync(client, projectId, baseline.Id, alternative.Id);

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await res.Content.ReadAsStringAsync();
        body.Should().Contain("INVALID_COMPARISON");
        body.Should().NotContain("environmentalDelta");
    }

    [Fact]
    public async Task Compare_GenuineZeroValues_RemainValid()
    {
        // 0°C is a real reading. Only an empty payload is missing evidence.
        const string zeros =
            """[{"polygonIndex":0,"area":4,"value":0,"classification":"Moderate"}]""";
        var client = await RegisterAsync();
        var (projectId, baseline, alternative) = await SetupPairAsync(client);
        baseline.BaseAnalysisRunId.Should().NotBeNull();
        await SetStoredValuesAsync(baseline.BaseAnalysisRunId!.Value, zeros);
        await SetStoredValuesAsync(await RunIdForScenarioAsync(alternative.Id), zeros);

        var res = await CompareAsync(client, projectId, baseline.Id, alternative.Id);

        res.StatusCode.Should().Be(HttpStatusCode.OK);
        var cmp = (await res.Content.ReadFromJsonAsync<ComparisonResponse>())!;
        cmp.Environmental.Areas.Should().ContainSingle();
        cmp.Environmental.Areas[0].BaselineValue.Should().Be(0);
        cmp.Environmental.Areas[0].AlternativeValue.Should().Be(0);
        cmp.Environmental.Areas[0].Delta.Should().Be(0);
        cmp.Environmental.MeanBaseline.Should().Be(0);
        cmp.Environmental.MeanAlternative.Should().Be(0);
        cmp.Environmental.MeanDelta.Should().Be(0);
    }

    [Fact]
    public async Task Compare_GeometryMismatch_StillRejected()
    {
        var client = await RegisterAsync();
        var (projectId, baseline, alternative) = await SetupPairAsync(client);
        await SetStoredValuesAsync(await RunIdForScenarioAsync(alternative.Id),
            """
            [{"polygonIndex":0,"area":4,"value":27,"classification":"Acceptable"},
             {"polygonIndex":1,"area":4,"value":30,"classification":"Moderate"}]
            """);

        var res = await CompareAsync(client, projectId, baseline.Id, alternative.Id);

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await res.Content.ReadAsStringAsync();
        body.Should().Contain("INVALID_COMPARISON");
        body.Should().Contain("same geometry");
        body.Should().NotContain("environmentalDelta");
    }

    [Fact]
    public void StrictReader_NullValuesJson_IsMissing_NotAnEmptySuccess()
    {
        // AnalysisResults.ValuesJson is NOT NULL, so a persisted null cannot be constructed
        // through the real schema. The service relies on this exact strict-read outcome:
        // null → Missing, which the whitespace HTTP cases above reject as INVALID_COMPARISON.
        var status = AnalysisSnapshot.ReadAreaValuesStrict(null, out var values);

        status.Should().Be(AnalysisSnapshot.ResultReadStatus.Missing);
        values.Should().BeEmpty();
    }

    [Fact]
    public async Task Compare_UnanalyzedAlternative_Returns400()
    {
        var client = await RegisterAsync();
        var pr = await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Cp2", null, null));
        var project = (await pr.Content.ReadFromJsonAsync<ProjectResponse>())!;
        var b = await client.PostAsJsonAsync($"/api/projects/{project.Id}/scenarios",
            new CreateScenarioRequest("B", null, null, null));
        var baseline = (await b.Content.ReadFromJsonAsync<ScenarioResponse>())!;
        var a = await client.PostAsJsonAsync($"/api/projects/{project.Id}/scenarios",
            new CreateScenarioRequest("A", null, baseline.Id, null));
        var alternative = (await a.Content.ReadFromJsonAsync<ScenarioResponse>())!;

        var res = await client.GetAsync(
            $"/api/projects/{project.Id}/comparison?baselineId={baseline.Id}&alternativeId={alternative.Id}");
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.Content.ReadAsStringAsync()).Should().Contain("no succeeded analysis");
    }

    [Fact]
    public async Task Compare_AlternativeWithoutOwnRun_DoesNotUseInheritedBaselineRun()
    {
        // Regression: an alternative inherited the baseline's BaseAnalysisRunId, and
        // comparison silently used that inherited run as the alternative's result.
        var client = await RegisterAsync();
        var (projectId, baseline, alternative) = await SetupPairAsync(
            client, analyzeAlternative: false);

        baseline.BaseAnalysisRunId.Should().NotBeNull();
        alternative.BaseAnalysisRunId.Should().Be(baseline.BaseAnalysisRunId);

        var res = await client.GetAsync(
            $"/api/projects/{projectId}/comparison?baselineId={baseline.Id}&alternativeId={alternative.Id}");

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await res.Content.ReadAsStringAsync();
        body.Should().Contain("no succeeded analysis");
        body.Should().NotContain("environmentalDelta");
        body.Should().NotContain(baseline.BaseAnalysisRunId!.Value.ToString());
    }

    [Fact]
    public async Task Compare_MixedCurrencies_StaysUnavailable()
    {
        // Regression: totals across USD + EUR were summed and mislabeled with one currency.
        var client = await RegisterAsync();
        var (projectId, baseline, alternative) = await SetupPairAsync(client);

        await client.PostAsJsonAsync($"/api/projects/{projectId}/cost-estimates",
            new Urbanova.Application.Costing.CreateCostEstimateRequest(
                10, "m2", 10m, null, "USD", null, baseline.Id));
        await client.PostAsJsonAsync($"/api/projects/{projectId}/cost-estimates",
            new Urbanova.Application.Costing.CreateCostEstimateRequest(
                10, "m2", 6m, null, "EUR", null, alternative.Id));

        var cmp = await client.GetFromJsonAsync<ComparisonResponse>(
            $"/api/projects/{projectId}/comparison?baselineId={baseline.Id}&alternativeId={alternative.Id}");
        cmp!.Cost.Status.Should().Be("Unavailable");
        cmp.Cost.Reason.Should().Contain("multiple currencies");
        cmp.Cost.BaselineTotal.Should().BeNull();
    }

    [Fact]
    public async Task Compare_WrongKinds_Returns400()
    {
        var client = await RegisterAsync();
        var (projectId, baseline, alternative) = await SetupPairAsync(client);

        // Swapped roles: alternative passed as baseline.
        var res = await client.GetAsync(
            $"/api/projects/{projectId}/comparison?baselineId={alternative.Id}&alternativeId={baseline.Id}");
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Compare_StaleAlternative_AfterParameterChange_Returns400_WithoutDelta()
    {
        // SC FR 010 / SC FR 011: a successful run whose inputs no longer match the scenario
        // must never be consumed as comparison evidence.
        var client = await RegisterAsync();
        var (projectId, baseline, alternative) = await SetupPairAsync(client);

        var upd = await client.PutAsJsonAsync($"/api/scenarios/{alternative.Id}",
            new UpdateScenarioRequest(null, new() { ["vegetationCoverPct"] = 50 }, alternative.RowVersion));
        upd.StatusCode.Should().Be(HttpStatusCode.OK);

        var res = await client.GetAsync(
            $"/api/projects/{projectId}/comparison?baselineId={baseline.Id}&alternativeId={alternative.Id}");
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await res.Content.ReadAsStringAsync();
        body.Should().Contain("no successful current analysis matching its current input state");
        body.Should().NotContain("environmentalDelta");
    }

    [Fact]
    public async Task Compare_StaleLinkedBaselineRun_Returns400_WithoutDelta()
    {
        // SC FR 010 / BR 07: site-state changes invalidate project runs via the approved
        // project update path; the baseline's linked source run is then not valid evidence.
        var client = await RegisterAsync();
        var (projectId, baseline, alternative) = await SetupPairAsync(client);

        var project = (await client.GetFromJsonAsync<ProjectResponse>($"/api/projects/{projectId}"))!;
        var upd = await client.PutAsJsonAsync($"/api/projects/{projectId}",
            new UpdateProjectRequest(project.Name, project.Description, project.Status,
                new SiteInput("Updated site", 24.7, 46.7, null, "EPSG:4326", null),
                project.RowVersion));
        upd.StatusCode.Should().Be(HttpStatusCode.OK);

        var res = await client.GetAsync(
            $"/api/projects/{projectId}/comparison?baselineId={baseline.Id}&alternativeId={alternative.Id}");
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await res.Content.ReadAsStringAsync();
        body.Should().Contain("Baseline scenario");
        body.Should().Contain("no successful current analysis matching its current input state");
        body.Should().NotContain("environmentalDelta");
    }

    [Fact]
    public async Task Compare_BaselineInputSnapshotMismatch_Returns400()
    {
        // SC FR 009 / SC FR 018: the linked run's recorded inputs must match the baseline
        // scenario's stored inputs; otherwise it cannot stand in as evidence for that state.
        var client = await RegisterAsync();
        var pr = await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Mismatch", null, null));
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

        // Baseline stores 20 while its linked run recorded 10.
        var bl = await client.PostAsJsonAsync($"/api/projects/{project.Id}/scenarios",
            new CreateScenarioRequest("Baseline", run.RunId, null, new() { ["vegetationCoverPct"] = 20 }));
        var baseline = (await bl.Content.ReadFromJsonAsync<ScenarioResponse>())!;
        baseline.Parameters["vegetationCoverPct"].Should().Be(20);

        var al = await client.PostAsJsonAsync($"/api/projects/{project.Id}/scenarios",
            new CreateScenarioRequest("Green", null, baseline.Id, null));
        var alternative = (await al.Content.ReadFromJsonAsync<ScenarioResponse>())!;
        (await client.PostAsJsonAsync($"/api/scenarios/{alternative.Id}/analyze",
            new AnalyzeScenarioRequest(null))).StatusCode.Should().Be(HttpStatusCode.Created);

        var res = await client.GetAsync(
            $"/api/projects/{project.Id}/comparison?baselineId={baseline.Id}&alternativeId={alternative.Id}");
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await res.Content.ReadAsStringAsync();
        body.Should().Contain("Baseline scenario");
        body.Should().Contain("no successful current analysis matching its current input state");
        body.Should().NotContain("environmentalDelta");
    }

    [Fact]
    public async Task Compare_CrossOwner_Returns403_MissingQuery_Returns400()
    {
        var alice = await RegisterAsync();
        var bob = await RegisterAsync();
        var (projectId, baseline, alternative) = await SetupPairAsync(alice);

        (await bob.GetAsync(
            $"/api/projects/{projectId}/comparison?baselineId={baseline.Id}&alternativeId={alternative.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await alice.GetAsync($"/api/projects/{projectId}/comparison"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
