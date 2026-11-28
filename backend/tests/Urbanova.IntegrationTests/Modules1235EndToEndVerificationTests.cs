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
using Urbanova.Domain;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Modules 1, 2, 3, and 5 Final End-to-End Verification Test Suite:
/// Executes complete cross-module integration pipelines connecting Authentication & RBAC (Module 1),
/// Project Management (Module 2), Input Processing & Geometry Extraction (Module 3),
/// and the Environmental Analysis Engine (Module 5).
/// </summary>
[Collection(IntegrationDbCollection.Name)]
public sealed class Modules1235EndToEndVerificationTests : IntegrationDbTestBase
{
    private const string TwoParcelGeoJson = """
        {
          "type": "FeatureCollection",
          "crs": { "type": "name", "properties": { "name": "EPSG:4326" } },
          "features": [
            {
              "type": "Feature",
              "properties": { "name": "Residential Block A", "zoning": "R-3" },
              "geometry": {
                "type": "Polygon",
                "coordinates": [[[31.450, 30.020], [31.455, 30.020], [31.455, 30.025], [31.450, 30.025], [31.450, 30.020]]]
              }
            },
            {
              "type": "Feature",
              "properties": { "name": "Commercial Plaza B", "zoning": "C-1" },
              "geometry": {
                "type": "Polygon",
                "coordinates": [[[31.455, 30.020], [31.460, 30.020], [31.460, 30.025], [31.455, 30.025], [31.455, 30.020]]]
              }
            }
          ]
        }
        """;

    private const string PointOnlyGeoJson = """
        {
          "type": "FeatureCollection",
          "crs": { "type": "name", "properties": { "name": "EPSG:4326" } },
          "features": [
            {
              "type": "Feature",
              "properties": { "name": "Survey Point 1" },
              "geometry": {
                "type": "Point",
                "coordinates": [31.450, 30.020]
              }
            }
          ]
        }
        """;

    private HttpClient _anon = null!;

    public Modules1235EndToEndVerificationTests(IntegrationDbFixture fixture) : base(fixture)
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

    private async Task<(HttpClient Client, AuthResponse Auth)> RegisterUserAsync(string prefix)
    {
        var email = $"{prefix}-{Guid.NewGuid():N}@urbanova.io";
        var res = await _anon.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest(email, "Str0ng!Pass123", null));
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var auth = (await res.Content.ReadFromJsonAsync<AuthResponse>())!;

        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return (client, auth);
    }

    [Fact]
    public async Task WorkflowA_Full_Authenticated_Project_Analysis_Pipeline_Succeeds()
    {
        // -------------------------------------------------------------------------
        // STEP 1 (Module 1): Authenticate Urban Planner User
        // -------------------------------------------------------------------------
        var (plannerClient, plannerAuth) = await RegisterUserAsync("planner-e2e");
        plannerAuth.AccessToken.Should().NotBeNullOrWhiteSpace();
        plannerAuth.RefreshToken.Should().NotBeNullOrWhiteSpace();

        // Verify /api/auth/me returns valid user identity
        var meRes = await plannerClient.GetAsync("/api/auth/me");
        meRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var me = await meRes.Content.ReadFromJsonAsync<CurrentUserResponse>();
        me.Should().NotBeNull();
        me!.Email.Should().Contain("planner-e2e");

        // -------------------------------------------------------------------------
        // STEP 2 (Module 2): Create Project with Site Coordinates
        // -------------------------------------------------------------------------
        var createProjectReq = new CreateProjectRequest(
            Name: "New Capital Urban District",
            Description: "E2E Cross-Module Verification Project",
            Site: new SiteInput(
                Address: "Plot 12, Capital District",
                City: "Cairo",
                Country: "Egypt",
                Latitude: 30.0225,
                Longitude: 31.4550,
                Crs: "EPSG:4326",
                AreaM2: 55000.0,
                BoundaryGeoJson: null
            )
        );

        var projRes = await plannerClient.PostAsJsonAsync("/api/projects", createProjectReq);
        projRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var project = (await projRes.Content.ReadFromJsonAsync<ProjectResponse>())!;
        project.Id.Should().NotBeEmpty();
        project.Name.Should().Be("New Capital Urban District");
        project.Site.Should().NotBeNull();
        project.Site!.Latitude.Should().Be(30.0225);

        // -------------------------------------------------------------------------
        // STEP 3 (Module 3): Upload Valid GeoJSON File
        // -------------------------------------------------------------------------
        var fileContent = new ByteArrayContent(Encoding.UTF8.GetBytes(TwoParcelGeoJson));
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/geo+json");
        using var formData = new MultipartFormDataContent();
        formData.Add(fileContent, "file", "site_parcels.geojson");

        var uploadRes = await plannerClient.PostAsync($"/api/projects/{project.Id}/files", formData);
        uploadRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var fileDto = (await uploadRes.Content.ReadFromJsonAsync<FileResponse>())!;
        fileDto.Id.Should().NotBeEmpty();
        fileDto.ProjectId.Should().Be(project.Id);
        fileDto.ValidationStatus.Should().Be("Valid");
        fileDto.FormatDetected.Should().Be("GeoJSON");

        // -------------------------------------------------------------------------
        // STEP 4 (Module 3): Extract Usable Geometry
        // -------------------------------------------------------------------------
        var extractRes = await plannerClient.PostAsync($"/api/files/{fileDto.Id}/extract-geometry", null);
        extractRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var geomDto = (await extractRes.Content.ReadFromJsonAsync<GeometryResponse>())!;
        geomDto.PolygonCount.Should().Be(2);
        geomDto.TotalArea.Should().BeGreaterThan(0);

        // -------------------------------------------------------------------------
        // STEP 5 (Module 5): Check Analysis Readiness Pre-Flight Diagnostic
        // -------------------------------------------------------------------------
        var readinessRes = await plannerClient.GetAsync(
            $"/api/projects/{project.Id}/analysis/readiness?analysisType=HeatAnalysis&fileId={fileDto.Id}");
        readinessRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var readiness = (await readinessRes.Content.ReadFromJsonAsync<AnalysisReadinessDto>())!;
        readiness.IsReady.Should().BeTrue();
        readiness.MissingMandatoryInputs.Should().BeEmpty();

        // -------------------------------------------------------------------------
        // STEP 6 (Module 5): Execute Heat Analysis MVP Run
        // -------------------------------------------------------------------------
        var analyzeReq = new AnalyzeRequest(
            FileId: fileDto.Id,
            Parameters: new Dictionary<string, double>
            {
                ["vegetationCoverPct"] = 20.0,
                ["albedo"] = 0.40,
                ["shadingPct"] = 10.0
            },
            AnalysisType: "HeatAnalysis",
            ClusteringMethod: "Adjacency-UnionFind-v1"
        );

        var runRes = await plannerClient.PostAsJsonAsync($"/api/projects/{project.Id}/analysis", analyzeReq);
        runRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var runResponse = (await runRes.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        runResponse.RunId.Should().NotBeEmpty();
        runResponse.ProjectId.Should().Be(project.Id);
        runResponse.AnalysisType.Should().Be("HeatAnalysis");
        runResponse.Status.Should().Be(AnalysisStatus.Succeeded.ToString());
        runResponse.Metric.Should().Be("LandSurfaceTempProxy");
        runResponse.Unit.Should().Be("Celsius");
        runResponse.IsCurrent.Should().BeTrue();
        runResponse.ThermalZones.Should().NotBeNull();
        runResponse.Assumptions.Should().NotBeNull();

        // -------------------------------------------------------------------------
        // STEP 7 (Module 5): Retrieve Analysis Run Details
        // -------------------------------------------------------------------------
        var getRunRes = await plannerClient.GetAsync($"/api/analysis/{runResponse.RunId}");
        getRunRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var retrievedRun = (await getRunRes.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        retrievedRun.RunId.Should().Be(runResponse.RunId);
        retrievedRun.Values.Should().HaveCount(2);

        // -------------------------------------------------------------------------
        // STEP 8: Database Integrity & Relationship Verification
        // -------------------------------------------------------------------------
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var dbUser = await db.Users.FindAsync(plannerAuth.UserId);
        dbUser.Should().NotBeNull();

        var dbProject = await db.Projects.Include(p => p.Site).SingleOrDefaultAsync(p => p.Id == project.Id);
        dbProject.Should().NotBeNull();
        dbProject!.Site.Should().NotBeNull();

        var dbFile = await db.EngineeringFiles.SingleOrDefaultAsync(f => f.Id == fileDto.Id);
        dbFile.Should().NotBeNull();
        dbFile!.ProjectId.Should().Be(project.Id);
        dbFile.ValidationStatus.Should().Be(FileValidationStatus.Valid);

        var dbRun = await db.AnalysisRuns.Include(r => r.Result).SingleOrDefaultAsync(r => r.Id == runResponse.RunId);
        dbRun.Should().NotBeNull();
        dbRun!.ProjectId.Should().Be(project.Id);
        dbRun.EngineeringFileId.Should().Be(fileDto.Id);
        dbRun.Result.Should().NotBeNull();
        dbRun.Result!.ThermalZonesJson.Should().NotBeNullOrWhiteSpace();
        dbRun.Result.AssumptionsJson.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task WorkflowB_Invalid_Input_Handling_And_Readiness_Block_Succeeds()
    {
        var (plannerClient, _) = await RegisterUserAsync("planner-fail");

        // 1. Invalid Project Creation: Latitude outside [-90, 90]
        var invalidProjRes = await plannerClient.PostAsJsonAsync("/api/projects", new CreateProjectRequest(
            Name: "Invalid Coordinates Project",
            Description: "Should be rejected",
            Site: new SiteInput(
                Address: "Test",
                City: "Cairo",
                Country: "Egypt",
                Latitude: 125.0, // Invalid latitude > 90
                Longitude: 31.0,
                Crs: "EPSG:4326",
                AreaM2: 1000.0,
                BoundaryGeoJson: null
            )
        ));
        invalidProjRes.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 2. Create valid project without geometry
        var validProjRes = await plannerClient.PostAsJsonAsync("/api/projects", new CreateProjectRequest(
            Name: "No Geometry Project",
            Description: "Geometry missing",
            Site: null
        ));
        validProjRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var proj = (await validProjRes.Content.ReadFromJsonAsync<ProjectResponse>())!;

        // 3. Upload Point-Only file
        var fileContent = new ByteArrayContent(Encoding.UTF8.GetBytes(PointOnlyGeoJson));
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/geo+json");
        using var formData = new MultipartFormDataContent();
        formData.Add(fileContent, "file", "points.geojson");

        var uploadRes = await plannerClient.PostAsync($"/api/projects/{proj.Id}/files", formData);
        uploadRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var file = (await uploadRes.Content.ReadFromJsonAsync<FileResponse>())!;

        // 4. Geometry extraction reports 0 polygons extracted (unprocessable entity)
        var extractRes = await plannerClient.PostAsync($"/api/files/{file.Id}/extract-geometry", null);
        extractRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // 5. Readiness check blocks analysis execution
        var readinessRes = await plannerClient.GetAsync($"/api/projects/{proj.Id}/analysis/readiness?fileId={file.Id}");
        readinessRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var readiness = (await readinessRes.Content.ReadFromJsonAsync<AnalysisReadinessDto>())!;
        readiness.IsReady.Should().BeFalse();
        readiness.MissingMandatoryInputs.Should().NotBeEmpty();

        // 6. Direct execution blocked with HTTP 422
        var runRes = await plannerClient.PostAsJsonAsync($"/api/projects/{proj.Id}/analysis", new AnalyzeRequest(
            FileId: file.Id,
            Parameters: new Dictionary<string, double>(),
            AnalysisType: "HeatAnalysis",
            ClusteringMethod: "Adjacency-UnionFind-v1"
        ));
        runRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // 7. Verify no analysis runs were persisted
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var runs = await db.AnalysisRuns.Where(r => r.ProjectId == proj.Id).ToListAsync();
        runs.Should().BeEmpty();
    }

    [Fact]
    public async Task WorkflowC_Cross_Tenant_And_Role_Based_Access_Control_Succeeds()
    {
        // Tenant A: Owner and Viewer
        var (ownerA, _) = await RegisterUserAsync("owner-a");
        var (viewerA, _) = await RegisterUserAsync("viewer-a");

        // Tenant B: Owner
        var (ownerB, _) = await RegisterUserAsync("owner-b");

        // Tenant A creates project
        var projRes = await ownerA.PostAsJsonAsync("/api/projects", new CreateProjectRequest(
            Name: "Confidential Urban Project A",
            Description: "Tenant A Only",
            Site: new SiteInput(
                Address: "Area 51",
                City: "Riyadh",
                Country: "Saudi Arabia",
                Latitude: 24.7136,
                Longitude: 46.6753,
                Crs: "EPSG:4326",
                AreaM2: 25000.0,
                BoundaryGeoJson: null
            )
        ));
        projRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var projA = (await projRes.Content.ReadFromJsonAsync<ProjectResponse>())!;

        // Tenant A uploads file
        var fileContent = new ByteArrayContent(Encoding.UTF8.GetBytes(TwoParcelGeoJson));
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/geo+json");
        using var formData = new MultipartFormDataContent();
        formData.Add(fileContent, "file", "parcels.geojson");
        var upRes = await ownerA.PostAsync($"/api/projects/{projA.Id}/files", formData);
        upRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var fileA = (await upRes.Content.ReadFromJsonAsync<FileResponse>())!;

        // Tenant A runs analysis
        var runRes = await ownerA.PostAsJsonAsync($"/api/projects/{projA.Id}/analysis", new AnalyzeRequest(
            FileId: fileA.Id,
            Parameters: new Dictionary<string, double>(),
            AnalysisType: "HeatAnalysis",
            ClusteringMethod: "Adjacency-UnionFind-v1"
        ));
        runRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var runA = (await runRes.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;

        // -------------------------------------------------------------------------
        // Cross-Tenant Access Checks: Tenant B must be denied across all endpoints
        // -------------------------------------------------------------------------
        var bGetProj = await ownerB.GetAsync($"/api/projects/{projA.Id}");
        bGetProj.StatusCode.Should().Match(c => c == HttpStatusCode.Forbidden || c == HttpStatusCode.NotFound);

        var bGetFiles = await ownerB.GetAsync($"/api/projects/{projA.Id}/files");
        bGetFiles.StatusCode.Should().Match(c => c == HttpStatusCode.Forbidden || c == HttpStatusCode.NotFound);

        var bGetRun = await ownerB.GetAsync($"/api/analysis/{runA.RunId}");
        bGetRun.StatusCode.Should().Match(c => c == HttpStatusCode.Forbidden || c == HttpStatusCode.NotFound);

        // -------------------------------------------------------------------------
        // Role-Based Access Control: Viewer role restrictions
        // -------------------------------------------------------------------------
        // Viewer attempting to trigger analysis execution must receive 403 Forbidden
        var viewerRunRes = await viewerA.PostAsJsonAsync($"/api/projects/{projA.Id}/analysis", new AnalyzeRequest(
            FileId: fileA.Id,
            Parameters: new Dictionary<string, double>(),
            AnalysisType: "HeatAnalysis",
            ClusteringMethod: "Adjacency-UnionFind-v1"
        ));
        viewerRunRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task WorkflowD_Stale_Run_Invalidation_And_Replay_Determinism_Succeeds()
    {
        var (planner, _) = await RegisterUserAsync("planner-stale");

        // 1. Create project with boundary
        var projRes = await planner.PostAsJsonAsync("/api/projects", new CreateProjectRequest(
            Name: "Dynamic Redevelopment Project",
            Description: "Testing staleness on geometry drift",
            Site: new SiteInput(
                Address: "Lot 10",
                City: "Cairo",
                Country: "Egypt",
                Latitude: 30.020,
                Longitude: 31.450,
                Crs: "EPSG:4326",
                AreaM2: 30000.0,
                BoundaryGeoJson: null
            )
        ));
        var proj = (await projRes.Content.ReadFromJsonAsync<ProjectResponse>())!;

        // 2. Upload file & extract geometry
        var fileContent = new ByteArrayContent(Encoding.UTF8.GetBytes(TwoParcelGeoJson));
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/geo+json");
        using var formData = new MultipartFormDataContent();
        formData.Add(fileContent, "file", "site.geojson");
        var upRes = await planner.PostAsync($"/api/projects/{proj.Id}/files", formData);
        var file = (await upRes.Content.ReadFromJsonAsync<FileResponse>())!;

        // 3. Execute Analysis Run 1
        var req = new AnalyzeRequest(
            FileId: file.Id,
            Parameters: new Dictionary<string, double>
            {
                ["vegetationCoverPct"] = 15.0,
                ["albedo"] = 0.25
            },
            AnalysisType: "HeatAnalysis",
            ClusteringMethod: "Adjacency-UnionFind-v1"
        );
        var runRes1 = await planner.PostAsJsonAsync($"/api/projects/{proj.Id}/analysis", req);
        runRes1.StatusCode.Should().Be(HttpStatusCode.Created);
        var run1 = (await runRes1.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        run1.IsCurrent.Should().BeTrue();

        // 4. Replay with identical inputs returns identical run (200 OK)
        var runResReplay = await planner.PostAsJsonAsync($"/api/projects/{proj.Id}/analysis", req);
        runResReplay.StatusCode.Should().Be(HttpStatusCode.OK);
        var runReplay = (await runResReplay.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        runReplay.RunId.Should().Be(run1.RunId);

        // 5. Modify Project Site metadata (geometry drift)
        var getProj = await planner.GetAsync($"/api/projects/{proj.Id}");
        var freshProj = (await getProj.Content.ReadFromJsonAsync<ProjectResponse>())!;

        var updateRes = await planner.PutAsJsonAsync($"/api/projects/{proj.Id}", new UpdateProjectRequest(
            Name: "Dynamic Redevelopment Project (Expanded)",
            Description: "Site boundary has been expanded",
            Status: "Active",
            Site: new SiteInput(
                Address: "Lot 10-12 (Expanded)",
                City: "Cairo",
                Country: "Egypt",
                Latitude: 30.025,
                Longitude: 31.455,
                Crs: "EPSG:4326",
                AreaM2: 75000.0,
                BoundaryGeoJson: null
            ),
            RowVersion: freshProj.RowVersion
        ));
        updateRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // 6. Verify that historical Run 1 is now marked as NOT current (stale)
        var listRes = await planner.GetAsync($"/api/projects/{proj.Id}/analysis");
        listRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var runsList = (await listRes.Content.ReadFromJsonAsync<IReadOnlyList<AnalysisRunResponse>>())!;
        var historicalRun = runsList.Single(r => r.RunId == run1.RunId);
        historicalRun.IsCurrent.Should().BeFalse();
    }
}
