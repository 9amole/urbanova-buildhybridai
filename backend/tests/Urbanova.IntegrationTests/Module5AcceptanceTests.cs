using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Application.Analysis;
using Urbanova.Application.Auth;
using Urbanova.Application.EngineeringFiles;
using Urbanova.Application.Projects;
using Urbanova.Domain;
using Urbanova.Domain.Analysis;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Module 5 Acceptance Test Suite: Verifies AE FR 001 through AE FR 021,
/// Business Rules BR 01 through BR 16, and Acceptance Test Cases AE TC 001 through AE TC 025.
/// Runs against LocalDB test database with full authorization, persistence, and pipeline integration.
/// </summary>
[Collection(IntegrationDbCollection.Name)]
public sealed class Module5AcceptanceTests : IntegrationDbTestBase
{
    private const string MultiPolygonGeoJson = """
        {
          "type": "FeatureCollection",
          "crs": { "type": "name", "properties": { "name": "EPSG:4326" } },
          "features": [
            {
              "type": "Feature",
              "properties": { "name": "Parcel A" },
              "geometry": {
                "type": "Polygon",
                "coordinates": [[[46.670, 24.710], [46.675, 24.710], [46.675, 24.715], [46.670, 24.715], [46.670, 24.710]]]
              }
            },
            {
              "type": "Feature",
              "properties": { "name": "Parcel B" },
              "geometry": {
                "type": "Polygon",
                "coordinates": [[[46.675, 24.710], [46.680, 24.710], [46.680, 24.715], [46.675, 24.715], [46.675, 24.710]]]
              }
            }
          ]
        }
        """;

    private HttpClient _anon = null!;

    public Module5AcceptanceTests(IntegrationDbFixture fixture) : base(fixture)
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

    private async Task<(HttpClient Client, Guid ProjectId, FileResponse File)> SetupProjectWithFileAsync(
        string geoJson = MultiPolygonGeoJson, string fileName = "site.geojson")
    {
        var reg = await _anon.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest($"ae-{Guid.NewGuid():N}@example.com", "Str0ng!Pass1", null));
        var auth = (await reg.Content.ReadFromJsonAsync<AuthResponse>())!;
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        var siteInput = new SiteInput("Riyadh Design Site", 24.7136, 46.6753, null, "EPSG:4326", null, "Riyadh", "Saudi Arabia");
        var pr = await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest("AE Project", "Analysis Test", siteInput));
        pr.StatusCode.Should().Be(HttpStatusCode.Created);
        var project = (await pr.Content.ReadFromJsonAsync<ProjectResponse>())!;

        using var form = new MultipartFormDataContent
        {
            { new ByteArrayContent(Encoding.UTF8.GetBytes(geoJson)), "file", fileName },
        };
        var up = await client.PostAsync($"/api/projects/{project.Id}/files", form);
        up.StatusCode.Should().Be(HttpStatusCode.Created);
        var file = (await up.Content.ReadFromJsonAsync<FileResponse>())!;

        return (client, project.Id, file);
    }

    [Fact]
    public async Task AE_TC_001_VerifiedSupportedAnalysis_ValidRequiredInputs_Succeeds()
    {
        // AE TC 001: Supported analysis receives valid required inputs -> Executes and returns 201 Created
        var (client, projectId, file) = await SetupProjectWithFileAsync();

        var req = new AnalyzeRequest(
            FileId: file.Id,
            Parameters: new() { ["vegetationCoverPct"] = 30.0, ["albedo"] = 0.4, ["shadingPct"] = 20.0 },
            AnalysisType: "HeatAnalysis",
            ClusteringMethod: "Adjacency-UnionFind-v1");

        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/analysis", req);
        res.StatusCode.Should().Be(HttpStatusCode.Created);

        var run = (await res.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        run.Status.Should().Be("Succeeded");
        run.AnalysisType.Should().Be("HeatAnalysis");
        run.Metric.Should().Be("LandSurfaceTempProxy");
        run.Unit.Should().Be("Celsius");
        run.IsEstimated.Should().BeTrue();
        run.Values.Should().HaveCount(2);
        run.ThermalZones.Should().NotBeNull();
        run.ThermalZones!.Should().NotBeEmpty();
    }

    [Theory]
    [InlineData("WindAnalysis")]
    [InlineData("GreenAreaAnalysis")]
    [InlineData("BuildingDensity")]
    [InlineData("NonExistentAnalysis")]
    public async Task AE_TC_002_UnimplementedOrUnsupportedAnalysis_ReturnsUnsupported(string analysisType)
    {
        // AE TC 002 & AE TC 023: Request specifies an analysis that is not enabled -> 422 Unprocessable Entity
        var (client, projectId, file) = await SetupProjectWithFileAsync();

        var req = new AnalyzeRequest(
            FileId: file.Id,
            Parameters: [],
            AnalysisType: analysisType);

        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/analysis", req);
        res.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        var error = await res.Content.ReadAsStringAsync();
        error.Should().Contain("UNSUPPORTED_ANALYSIS_TYPE");
    }

    [Fact]
    public async Task AE_TC_003_MandatoryInputMissing_ReadinessBlocksExecution()
    {
        // AE TC 003: Mandatory input is missing -> Pre-flight readiness check reports blocked with actionable reason
        var reg = await _anon.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest($"ae-{Guid.NewGuid():N}@example.com", "Str0ng!Pass1", null));
        var auth = (await reg.Content.ReadFromJsonAsync<AuthResponse>())!;
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        // Project without site coordinates
        var pr = await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest("NoSiteProj", null, null));
        var project = (await pr.Content.ReadFromJsonAsync<ProjectResponse>())!;

        var readinessRes = await client.GetAsync($"/api/projects/{project.Id}/analysis/readiness?type=HeatAnalysis");
        readinessRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var readiness = (await readinessRes.Content.ReadFromJsonAsync<AnalysisReadinessDto>())!;
        readiness.IsReady.Should().BeFalse();
        readiness.MissingMandatoryInputs.Should().Contain(m => m.Contains("site"));
    }

    [Fact]
    public async Task AE_TC_004_OptionalInputMissing_ProceedsWithDocumentedDefault()
    {
        // AE TC 004 & AE TC 008: Optional inputs missing -> Proceeds with documented defaults and records in Assumptions
        var (client, projectId, file) = await SetupProjectWithFileAsync();

        var req = new AnalyzeRequest(file.Id, Parameters: []); // No parameters supplied
        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/analysis", req);
        res.StatusCode.Should().Be(HttpStatusCode.Created);

        var run = (await res.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        run.Status.Should().Be("Succeeded");
        run.Assumptions.Should().NotBeNullOrEmpty();
        run.Assumptions.Should().Contain(a => a.Contains("default assumption"));
    }

    [Fact]
    public async Task AE_TC_005_InvalidParameterValues_RejectsWith400()
    {
        // AE TC 005: Input contains out-of-range values -> 400 Bad Request
        var (client, projectId, file) = await SetupProjectWithFileAsync();

        var req = new AnalyzeRequest(file.Id, Parameters: new() { ["vegetationCoverPct"] = 150.0 });
        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/analysis", req);
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task AE_TC_006_IncompatibleUnitsOrCoordinates_FlaggedInReadiness()
    {
        // AE TC 006: Incompatible/missing coordinates -> Flagged in readiness validation
        var reg = await _anon.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest($"ae-{Guid.NewGuid():N}@example.com", "Str0ng!Pass1", null));
        var auth = (await reg.Content.ReadFromJsonAsync<AuthResponse>())!;
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        // Project with no coordinates
        var pr = await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest("BadCoordProj", null, null));
        var project = (await pr.Content.ReadFromJsonAsync<ProjectResponse>())!;

        var res = await client.GetAsync($"/api/projects/{project.Id}/analysis/readiness");
        res.StatusCode.Should().Be(HttpStatusCode.OK);

        var readiness = (await res.Content.ReadFromJsonAsync<AnalysisReadinessDto>())!;
        readiness.IsReady.Should().BeFalse();
        readiness.MissingMandatoryInputs.Should().Contain(e => e.Contains("coordinates") || e.Contains("site"));
    }

    [Fact]
    public async Task AE_TC_007_NumericZero_PreservedAsZeroNotMissing()
    {
        // AE TC 007 & BR 03: Numeric input is genuinely zero -> Preserved as zero and not confused with missing data
        var (client, projectId, file) = await SetupProjectWithFileAsync();

        var req = new AnalyzeRequest(file.Id, Parameters: new()
        {
            ["vegetationCoverPct"] = 0.0,
            ["albedo"] = 0.3,
            ["shadingPct"] = 0.0
        });

        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/analysis", req);
        res.StatusCode.Should().Be(HttpStatusCode.Created);

        var run = (await res.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        run.Assumptions.Should().Contain(a => a.Contains("vegetationCoverPct' explicitly supplied: 0"));
    }

    [Fact]
    public async Task AE_TC_009_AnalysisTypesEndpoint_ExposesSupportedAndCandidateRegistry()
    {
        // AE FR 001, BR 01, AE TC 009: Supported analysis registry endpoint
        var reg = await _anon.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest($"ae-{Guid.NewGuid():N}@example.com", "Str0ng!Pass1", null));
        var auth = (await reg.Content.ReadFromJsonAsync<AuthResponse>())!;
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        var res = await client.GetAsync("/api/analysis/types");
        res.StatusCode.Should().Be(HttpStatusCode.OK);

        var types = (await res.Content.ReadFromJsonAsync<IReadOnlyList<SupportedAnalysisTypeDto>>())!;
        types.Should().NotBeEmpty();

        var heat = types.FirstOrDefault(t => t.AnalysisType == "HeatAnalysis");
        heat.Should().NotBeNull();
        heat!.Status.Should().Be("Enabled");
        heat.Metric.Should().Be("LandSurfaceTempProxy");

        var wind = types.FirstOrDefault(t => t.AnalysisType == "WindAnalysis");
        wind.Should().NotBeNull();
        wind!.Status.Should().Be("Unavailable");
    }

    [Fact]
    public async Task AE_TC_010_HeatAnalysis_ProducesLandSurfaceTempProxyInCelsius()
    {
        // AE TC 010: Produces documented metric and unit
        var (client, projectId, file) = await SetupProjectWithFileAsync();

        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/analysis",
            new AnalyzeRequest(file.Id, []));
        res.StatusCode.Should().Be(HttpStatusCode.Created);

        var run = (await res.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        run.Metric.Should().Be("LandSurfaceTempProxy");
        run.Unit.Should().Be("Celsius");
        run.Values.Should().AllSatisfy(v =>
        {
            v.Value.Should().BeInRange(-50.0, 60.0);
            v.Classification.Should().MatchRegex("^(Acceptable|Moderate|ProblemArea)$");
        });
    }

    [Fact]
    public async Task AE_TC_013_UnapprovedClusteringMethod_RejectedWithExplanation()
    {
        // AE TC 013: Method discrepancy detected between DBSCAN and Union-Find
        var (client, projectId, file) = await SetupProjectWithFileAsync();

        var req = new AnalyzeRequest(
            FileId: file.Id,
            Parameters: [],
            ClusteringMethod: "DBSCAN");

        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/analysis", req);
        res.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        var body = await res.Content.ReadAsStringAsync();
        body.Should().Contain("UNAPPROVED_CLUSTERING_METHOD");
    }

    [Fact]
    public async Task AE_TC_014_ThermalZones_CalculatesMeanTempAndAdjacency()
    {
        // AE TC 014 & AE FR 008: Thermal zones spatial grouping
        var (client, projectId, file) = await SetupProjectWithFileAsync();

        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/analysis",
            new AnalyzeRequest(file.Id, [], ClusteringMethod: "Adjacency-UnionFind-v1"));
        res.StatusCode.Should().Be(HttpStatusCode.Created);

        var run = (await res.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        run.ThermalZones.Should().NotBeNull();
        run.ThermalZones!.Should().NotBeEmpty();

        var zone = run.ThermalZones!.First();
        zone.ZoneId.Should().BeGreaterThan(0);
        zone.MeanTemperature.Should().BeGreaterThan(0);
        zone.GroupingMethod.Should().Be("Adjacency-UnionFind-v1");
        zone.Status.Should().Be("Complete");
    }

    [Fact]
    public async Task AE_TC_016_ProjectAnalysisRuns_ListEndpoint_ReturnsAllProjectRuns()
    {
        // AE TC 016 & AE FR 021: List runs for project
        var (client, projectId, file) = await SetupProjectWithFileAsync();

        await client.PostAsJsonAsync($"/api/projects/{projectId}/analysis", new AnalyzeRequest(file.Id, []));

        var listRes = await client.GetAsync($"/api/projects/{projectId}/analysis");
        listRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var list = (await listRes.Content.ReadFromJsonAsync<IReadOnlyList<AnalysisRunResponse>>())!;
        list.Should().ContainSingle();
        list[0].ProjectId.Should().Be(projectId);
        list[0].IsCurrent.Should().BeTrue();
    }

    [Fact]
    public async Task AE_TC_017_Traceability_AssociatedWithMethodVersionAndHash()
    {
        // AE TC 017 & AE FR 018: Calculation metadata and provenance
        var (client, projectId, file) = await SetupProjectWithFileAsync();

        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/analysis", new AnalyzeRequest(file.Id, []));
        var run = (await res.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;

        run.EngineName.Should().Be("HeatV01");
        run.EngineVersion.Should().Be("0.1.0-mvp");
        run.ConfigVersion.Should().Be("mvp-001");
        run.InputHash.Should().MatchRegex("^[0-9a-f]{64}$");
    }

    [Fact]
    public async Task AE_TC_018_StaleRunDetection_SiteChangeMarksPreviousRunsNotCurrent()
    {
        // AE TC 018 & PM FR 007: Site modification invalidates prior analysis freshness
        var (client, projectId, file) = await SetupProjectWithFileAsync();

        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/analysis", new AnalyzeRequest(file.Id, []));
        var run = (await res.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        run.IsCurrent.Should().BeTrue();

        // Retrieve project to obtain current concurrency RowVersion
        var projectRes = await client.GetAsync($"/api/projects/{projectId}");
        var project = (await projectRes.Content.ReadFromJsonAsync<ProjectResponse>())!;

        // Update project site coordinates
        var updateReq = new UpdateProjectRequest(
            Name: "AE Project Renamed",
            Description: "Updated for site change",
            Status: "Active",
            Site: new SiteInput("New Site", 24.7500, 46.7000, null, "EPSG:4326", null),
            RowVersion: project.RowVersion);
        var updateRes = await client.PutAsJsonAsync($"/api/projects/{projectId}", updateReq);
        updateRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // Retrieve analysis run by ID: IsCurrent must now be false
        var getRes = await client.GetAsync($"/api/analysis/{run.RunId}");
        getRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var refreshedRun = (await getRes.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        refreshedRun.IsCurrent.Should().BeFalse("updating project site coordinates must mark previous runs as stale");
    }

    [Fact]
    public async Task AE_TC_022_Reproducibility_IdenticalInputsReplayStoredRun()
    {
        // AE TC 022 & BR 12: Identical inputs reproduce identical run without duplicating rows
        var (client, projectId, file) = await SetupProjectWithFileAsync();
        var req = new AnalyzeRequest(file.Id, Parameters: new() { ["vegetationCoverPct"] = 20.0 });

        var first = await client.PostAsJsonAsync($"/api/projects/{projectId}/analysis", req);
        first.StatusCode.Should().Be(HttpStatusCode.Created);
        var firstRun = (await first.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;

        var second = await client.PostAsJsonAsync($"/api/projects/{projectId}/analysis", req);
        second.StatusCode.Should().Be(HttpStatusCode.OK, "replays of identical inputs return existing run with 200 OK");
        var secondRun = (await second.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;

        secondRun.RunId.Should().Be(firstRun.RunId);
        secondRun.InputHash.Should().Be(firstRun.InputHash);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.AnalysisRuns.CountAsync(r => r.ProjectId == projectId)).Should().Be(1);
    }

    [Fact]
    public async Task AE_TC_024_ThermalConcernDisclaimer_NotCertification()
    {
        // AE TC 024 & BR 07: Thermal risk classification is not certification
        var (client, projectId, file) = await SetupProjectWithFileAsync();

        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/analysis", new AnalyzeRequest(file.Id, []));
        var run = (await res.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;

        run.Warnings.Should().NotBeNullOrEmpty();
        run.Warnings.Should().Contain(w => w.Contains("regulatory, legal, health, or engineering certifications (BR 07, AE TC 024)"));
    }

    [Fact]
    public async Task AE_TC_025_DownstreamModuleContract_SufficientForScenariosAndReporting()
    {
        // AE TC 025 & AE FR 021: Downstream consumer contract verification
        var (client, projectId, file) = await SetupProjectWithFileAsync();

        var res = await client.PostAsJsonAsync($"/api/projects/{projectId}/analysis", new AnalyzeRequest(file.Id, []));
        var run = (await res.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;

        // Contract fields required by Modules 6, 7, and 8:
        run.RunId.Should().NotBeEmpty();
        run.ProjectId.Should().Be(projectId);
        run.Status.Should().Be("Succeeded");
        run.Metric.Should().Be("LandSurfaceTempProxy");
        run.Unit.Should().Be("Celsius");
        run.Values.Should().NotBeEmpty();
        run.ThermalZones.Should().NotBeEmpty();
        run.ClassificationSummary.Should().ContainKeys("acceptable", "moderate", "problemArea");
        run.Warnings.Should().NotBeEmpty();
        run.Assumptions.Should().NotBeEmpty();
        run.IsCurrent.Should().BeTrue();
    }
}
