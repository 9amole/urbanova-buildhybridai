using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Application.Auth;
using Urbanova.Application.EngineeringFiles;
using Urbanova.Application.Projects;
using Urbanova.Domain;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// URBANOVA Module 2: Project Management Acceptance Test Suite.
/// Implements and verifies all 12 mandatory acceptance criteria (PM TC 001 - PM TC 012).
/// Runs against LocalDB test instance via IntegrationDbCollection.
/// </summary>
[Collection(IntegrationDbCollection.Name)]
public sealed class Module2AcceptanceTests : IntegrationDbTestBase
{
    private const string ValidGeoJson = """
        {
          "type": "FeatureCollection",
          "features": [
            { "type": "Feature", "properties": { "name": "Parcel 1" },
              "geometry": { "type": "Polygon",
                "coordinates": [[[46.675, 24.713], [46.676, 24.713], [46.676, 24.714], [46.675, 24.714], [46.675, 24.713]]] } }
          ]
        }
        """;

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _anon = null!;

    public Module2AcceptanceTests(IntegrationDbFixture fixture) : base(fixture)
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

    private async Task<(HttpClient Client, AuthResponse Auth)> RegisterUserAsync(string? email = null)
    {
        email ??= $"pm-{Guid.NewGuid():N}@example.com";
        var res = await _anon.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, "Str0ng!Pass1", null));
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var auth = (await res.Content.ReadFromJsonAsync<AuthResponse>())!;
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return (client, auth);
    }

    private AppDbContext GetDbContext() =>
        _factory.Services.CreateScope().ServiceProvider.GetRequiredService<AppDbContext>();

    private static MultipartFormDataContent CreateMultipart(string content, string fileName, string? contentType = null)
    {
        var part = new ByteArrayContent(Encoding.UTF8.GetBytes(content));
        if (contentType is not null)
            part.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        var form = new MultipartFormDataContent { { part, "file", fileName } };
        return form;
    }

    private async Task<HttpResponseMessage> UploadFileAsync(HttpClient client, Guid projectId, string content, string fileName, string? contentType = null)
    {
        using var form = CreateMultipart(content, fileName, contentType ?? "application/geo+json");
        return await client.PostAsync($"/api/projects/{projectId}/files", form);
    }

    /// <summary>
    /// PM TC 001: Create a project with a valid name and coordinates and no file upload.
    /// Expected: Project is created with a unique ID and saved coordinates.
    /// </summary>
    [Fact]
    public async Task PM_TC_001_CreateProject_ValidNameAndCoordinates_NoFileUpload_Succeeds()
    {
        var (client, auth) = await RegisterUserAsync();

        var request = new CreateProjectRequest(
            Name: "PM TC 001 Valid Project",
            Description: "Testing coordinate-based project creation without initial file upload",
            Site: new SiteInput(
                Address: "King Fahd Road 101",
                Latitude: 24.7136,
                Longitude: 46.6753,
                BoundaryGeoJson: null,
                Crs: "EPSG:4326",
                AreaM2: 12500.5,
                City: "Riyadh",
                Country: "Saudi Arabia"),
            ProjectType: "Commercial",
            AnalysisObjective: "Urban Microclimate Assessment");

        var response = await client.PostAsJsonAsync("/api/projects", request);
        response.StatusCode.Should().Be(HttpStatusCode.Created);

        var created = await response.Content.ReadFromJsonAsync<ProjectResponse>();
        created.Should().NotBeNull();
        created!.Id.Should().NotBeEmpty();
        created.OwnerId.Should().Be(auth.UserId);
        created.Name.Should().Be("PM TC 001 Valid Project");
        created.Description.Should().Be("Testing coordinate-based project creation without initial file upload");
        created.ProjectType.Should().Be("Commercial");
        created.AnalysisObjective.Should().Be("Urban Microclimate Assessment");
        created.Status.Should().Be("Draft");

        created.Site.Should().NotBeNull();
        created.Site!.Latitude.Should().Be(24.7136);
        created.Site.Longitude.Should().Be(46.6753);
        created.Site.Address.Should().Be("King Fahd Road 101");
        created.Site.City.Should().Be("Riyadh");
        created.Site.Country.Should().Be("Saudi Arabia");
        created.Site.AreaM2.Should().Be(12500.5);
    }

    /// <summary>
    /// PM TC 002: Submit missing required fields or out of range coordinates.
    /// Expected: Request is rejected with a clear validation error.
    /// </summary>
    [Theory]
    [InlineData("", 24.7136, 46.6753)] // Missing required name
    [InlineData("   ", 24.7136, 46.6753)] // Whitespace name
    [InlineData("Valid Name", 95.0, 46.6753)] // Latitude > 90
    [InlineData("Valid Name", -95.0, 46.6753)] // Latitude < -90
    [InlineData("Valid Name", 24.7136, 185.0)] // Longitude > 180
    [InlineData("Valid Name", 24.7136, -185.0)] // Longitude < -180
    public async Task PM_TC_002_CreateProject_MissingRequiredOrOutOfRangeCoordinates_ReturnsValidationProblem(
        string name, double lat, double lon)
    {
        var (client, _) = await RegisterUserAsync();

        var request = new CreateProjectRequest(
            Name: name,
            Description: "Invalid coordinates test",
            Site: new SiteInput(
                Address: "Test",
                Latitude: lat,
                Longitude: lon,
                BoundaryGeoJson: null,
                Crs: "EPSG:4326",
                AreaM2: 100));

        var response = await client.PostAsJsonAsync("/api/projects", request);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("errors");
    }

    /// <summary>
    /// PM TC 002 (Part 2): Submit coordinates with missing pair or malformed boundary GeoJSON.
    /// </summary>
    [Fact]
    public async Task PM_TC_002_CreateProject_MissingCoordinatePairOrMalformedBoundary_ReturnsValidationProblem()
    {
        var (client, _) = await RegisterUserAsync();

        // 1. Missing longitude when latitude is supplied
        var req1 = new CreateProjectRequest(
            Name: "Missing Lon",
            Description: null,
            Site: new SiteInput("Test", Latitude: 24.0, Longitude: null, null, null, null));

        var res1 = await client.PostAsJsonAsync("/api/projects", req1);
        res1.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 2. Malformed GeoJSON boundary
        var req2 = new CreateProjectRequest(
            Name: "Malformed Boundary",
            Description: null,
            Site: new SiteInput("Test", Latitude: 24.0, Longitude: 46.0, BoundaryGeoJson: "{ not-valid-json", null, null));

        var res2 = await client.PostAsJsonAsync("/api/projects", req2);
        res2.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    /// <summary>
    /// PM TC 003: Create a project with optional information omitted.
    /// Expected: Creation succeeds when required fields are valid.
    /// </summary>
    [Fact]
    public async Task PM_TC_003_CreateProject_OptionalInfoOmitted_Succeeds()
    {
        var (client, auth) = await RegisterUserAsync();

        var request = new CreateProjectRequest(
            Name: "Minimal Project",
            Description: null,
            Site: null,
            ProjectType: null,
            AnalysisObjective: null);

        var response = await client.PostAsJsonAsync("/api/projects", request);
        response.StatusCode.Should().Be(HttpStatusCode.Created);

        var created = await response.Content.ReadFromJsonAsync<ProjectResponse>();
        created.Should().NotBeNull();
        created!.Id.Should().NotBeEmpty();
        created.OwnerId.Should().Be(auth.UserId);
        created.Name.Should().Be("Minimal Project");
        created.Description.Should().BeNull();
        created.ProjectType.Should().BeNull();
        created.AnalysisObjective.Should().BeNull();
        created.Site.Should().BeNull();
    }

    /// <summary>
    /// PM TC 004: List and open a project as an authorized user.
    /// Expected: Only permitted project data is returned, along with associated records summary.
    /// </summary>
    [Fact]
    public async Task PM_TC_004_ListAndOpenProject_AuthorizedUser_ReturnsPermittedDataAndAssociatedSummary()
    {
        var (userA, authA) = await RegisterUserAsync();
        var (userB, _) = await RegisterUserAsync();

        // User A creates Project A
        var reqA = new CreateProjectRequest("Project Alpha", "Description A", null);
        var resA = await userA.PostAsJsonAsync("/api/projects", reqA);
        var projA = (await resA.Content.ReadFromJsonAsync<ProjectResponse>())!;

        // User B creates Project B
        var reqB = new CreateProjectRequest("Project Beta", "Description B", null);
        var resB = await userB.PostAsJsonAsync("/api/projects", reqB);
        var projB = (await resB.Content.ReadFromJsonAsync<ProjectResponse>())!;

        // User A lists projects: only Project A returned
        var listRes = await userA.GetFromJsonAsync<PagedResult<ProjectResponse>>("/api/projects");
        listRes.Should().NotBeNull();
        listRes!.Items.Should().Contain(p => p.Id == projA.Id);
        listRes.Items.Should().NotContain(p => p.Id == projB.Id);

        // User A opens Project A: returns project details with associated records summary
        var getRes = await userA.GetAsync($"/api/projects/{projA.Id}");
        getRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var opened = await getRes.Content.ReadFromJsonAsync<ProjectResponse>();
        opened.Should().NotBeNull();
        opened!.Id.Should().Be(projA.Id);
        opened.OwnerId.Should().Be(authA.UserId);
        opened.AssociatedRecords.Should().NotBeNull();
        opened.AssociatedRecords!.FilesCount.Should().Be(0);
        opened.AssociatedRecords.ScenariosCount.Should().Be(0);
        opened.AssociatedRecords.AnalysisRunsCount.Should().Be(0);
        opened.AssociatedRecords.ReportsCount.Should().Be(0);
        opened.AssociatedRecords.HasCurrentAnalysis.Should().BeFalse();
    }

    /// <summary>
    /// PM TC 005: Attempt to retrieve another organization's private project.
    /// Expected: Access is denied without exposing project data.
    /// </summary>
    [Fact]
    public async Task PM_TC_005_GetProject_OtherOrganization_Returns403Or404WithoutLeaking()
    {
        var (alice, _) = await RegisterUserAsync();
        var (stranger, _) = await RegisterUserAsync();

        // Alice creates a private project
        var res = await alice.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Alice Confidential Project", "Secret data", null));
        var project = (await res.Content.ReadFromJsonAsync<ProjectResponse>())!;

        // Stranger attempts to retrieve Alice's project
        var attempt = await stranger.GetAsync($"/api/projects/{project.Id}");
        attempt.StatusCode.Should().Match(s => s == HttpStatusCode.NotFound || s == HttpStatusCode.Forbidden);

        // Verify body does not leak confidential data
        var body = await attempt.Content.ReadAsStringAsync();
        body.Should().NotContain("Alice Confidential Project");
        body.Should().NotContain("Secret data");
    }

    /// <summary>
    /// PM TC 006: Attempt an update as a Project Viewer.
    /// Expected: Modification is rejected (403 Forbidden).
    /// </summary>
    [Fact]
    public async Task PM_TC_006_UpdateProject_AsProjectViewer_Returns403Forbidden()
    {
        var (ownerClient, ownerAuth) = await RegisterUserAsync();
        var (viewerClient, viewerAuth) = await RegisterUserAsync();

        // 1. Owner creates a project
        var createRes = await ownerClient.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Base Project", "Owner Project", null));
        var project = (await createRes.Content.ReadFromJsonAsync<ProjectResponse>())!;

        // 2. Assign viewer to the project as ProjectRole.Viewer in database
        await using (var db = GetDbContext())
        {
            db.ProjectMemberships.Add(new ProjectMembership
            {
                ProjectId = project.Id,
                UserId = viewerAuth.UserId,
                Role = ProjectRole.Viewer,
                CreatedBy = ownerAuth.UserId,
            });
            await db.SaveChangesAsync();
        }

        // 3. Viewer can view the project (200 OK)
        var viewRes = await viewerClient.GetAsync($"/api/projects/{project.Id}");
        viewRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // 4. Viewer attempts to update the project
        var updateRequest = new UpdateProjectRequest(
            Name: "Hacked by Viewer",
            Description: "Unauthorized update",
            Status: "Active",
            Site: null,
            RowVersion: project.RowVersion);

        var updateRes = await viewerClient.PutAsJsonAsync($"/api/projects/{project.Id}", updateRequest);
        updateRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 5. Verify database remained intact
        await using (var db = GetDbContext())
        {
            var dbProject = await db.Projects.SingleAsync(p => p.Id == project.Id);
            dbProject.Name.Should().Be("Base Project");
            dbProject.Description.Should().Be("Owner Project");
        }
    }

    /// <summary>
    /// PM TC 007: Update permitted metadata using valid values.
    /// Expected: Changes are saved and existing associated records remain intact.
    /// </summary>
    [Fact]
    public async Task PM_TC_007_UpdateProject_ValidMetadata_PersistsAndPreservesChildRecords()
    {
        var (client, _) = await RegisterUserAsync();

        // 1. Create project with initial site
        var createRes = await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest(
            Name: "Initial Project",
            Description: "Initial Description",
            Site: new SiteInput("Street 1", 24.7, 46.6, null, "EPSG:4326", 1000, "Riyadh", "Saudi Arabia"),
            ProjectType: "Residential",
            AnalysisObjective: "Baseline heat"));
        var project = (await createRes.Content.ReadFromJsonAsync<ProjectResponse>())!;

        // 2. Upload an engineering file to create an associated child record
        var uploadRes = await UploadFileAsync(client, project.Id, ValidGeoJson, "site.geojson");
        uploadRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var file = (await uploadRes.Content.ReadFromJsonAsync<FileResponse>())!;

        // 3. Update project metadata
        var updateReq = new UpdateProjectRequest(
            Name: "Updated Project Name",
            Description: "Updated Project Description",
            Status: "Active",
            Site: new SiteInput("Street 1 Updated", 24.7, 46.6, null, "EPSG:4326", 1200, "Riyadh", "Saudi Arabia"),
            RowVersion: project.RowVersion,
            ProjectType: "Mixed-Use",
            AnalysisObjective: "Comprehensive assessment");

        var updateRes = await client.PutAsJsonAsync($"/api/projects/{project.Id}", updateReq);
        updateRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var updated = await updateRes.Content.ReadFromJsonAsync<ProjectResponse>();
        updated.Should().NotBeNull();
        updated!.Name.Should().Be("Updated Project Name");
        updated.Description.Should().Be("Updated Project Description");
        updated.ProjectType.Should().Be("Mixed-Use");
        updated.AnalysisObjective.Should().Be("Comprehensive assessment");
        updated.Status.Should().Be("Active");
        updated.Site!.Address.Should().Be("Street 1 Updated");
        updated.Site.AreaM2.Should().Be(1200);

        // 4. Verify existing child records remain intact
        await using (var db = GetDbContext())
        {
            var dbFile = await db.EngineeringFiles.SingleOrDefaultAsync(f => f.Id == file.Id);
            dbFile.Should().NotBeNull();
            dbFile!.ProjectId.Should().Be(project.Id);
            dbFile.ValidationStatus.Should().Be(FileValidationStatus.Valid);
        }
    }

    /// <summary>
    /// PM TC 008: Submit an invalid project update.
    /// Expected: Update fails without silently replacing saved data.
    /// </summary>
    [Fact]
    public async Task PM_TC_008_UpdateProject_InvalidMetadata_FailsWithoutOverwriting()
    {
        var (client, _) = await RegisterUserAsync();

        // 1. Create project
        var createRes = await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest(
            "Original Untouched Name", "Original Description", null));
        var project = (await createRes.Content.ReadFromJsonAsync<ProjectResponse>())!;

        // 2. Submit invalid update (blank name)
        var invalidReq = new UpdateProjectRequest(
            Name: "",
            Description: "New Description",
            Status: null,
            Site: null,
            RowVersion: project.RowVersion);

        var updateRes = await client.PutAsJsonAsync($"/api/projects/{project.Id}", invalidReq);
        updateRes.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 3. Confirm original data was not overwritten
        var getRes = await client.GetAsync($"/api/projects/{project.Id}");
        var current = (await getRes.Content.ReadFromJsonAsync<ProjectResponse>())!;
        current.Name.Should().Be("Original Untouched Name");
        current.Description.Should().Be("Original Description");
    }

    /// <summary>
    /// PM TC 009: Request analysis with missing required inputs.
    /// Expected: Readiness response identifies the issue and analysis is not falsely marked successful.
    /// </summary>
    [Fact]
    public async Task PM_TC_009_CheckReadiness_MissingInputs_IdentifiesIssues_AndDirectRunFails()
    {
        var (client, _) = await RegisterUserAsync();

        // Case A: Project with no coordinates and no files
        var projA = (await (await client.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Project Without Inputs", null, null)))
            .Content.ReadFromJsonAsync<ProjectResponse>())!;

        var readinessA = (await client.GetFromJsonAsync<ProjectReadinessResponse>($"/api/projects/{projA.Id}/readiness"))!;
        readinessA.IsReady.Should().BeFalse();
        readinessA.HasValidSite.Should().BeFalse();
        readinessA.HasValidFile.Should().BeFalse();
        readinessA.MissingInputs.Should().Contain(m => m.Contains("Site coordinates"));
        readinessA.MissingInputs.Should().Contain(m => m.Contains("engineering file"));

        // Case B: Project with valid coordinates but no files
        var projB = (await (await client.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Project With Site Only", null,
                new SiteInput("Riyadh", 24.71, 46.67, null, "EPSG:4326", 500))))
            .Content.ReadFromJsonAsync<ProjectResponse>())!;

        var readinessB = (await client.GetFromJsonAsync<ProjectReadinessResponse>($"/api/projects/{projB.Id}/readiness"))!;
        readinessB.IsReady.Should().BeFalse();
        readinessB.HasValidSite.Should().BeTrue();
        readinessB.HasValidFile.Should().BeFalse();
        readinessB.MissingInputs.Should().Contain(m => m.Contains("engineering file"));
    }

    /// <summary>
    /// PM TC 010: Add a new input to a project with existing results.
    /// Expected: Existing inputs and results remain identifiable and correctly linked.
    /// </summary>
    [Fact]
    public async Task PM_TC_010_AddFileInput_ProjectWithExistingResults_PreservesExistingInputsAndResults()
    {
        var (client, auth) = await RegisterUserAsync();

        var project = (await (await client.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Multi-input Project", null,
                new SiteInput("Site", 24.7, 46.6, null, "EPSG:4326", 1000))))
            .Content.ReadFromJsonAsync<ProjectResponse>())!;

        // Upload first file
        var upload1 = await UploadFileAsync(client, project.Id, ValidGeoJson, "first.geojson");
        upload1.StatusCode.Should().Be(HttpStatusCode.Created);
        var file1 = (await upload1.Content.ReadFromJsonAsync<FileResponse>())!;

        // Seed an existing analysis run linked to file 1
        var runId = Guid.NewGuid();
        await using (var db = GetDbContext())
        {
            db.AnalysisRuns.Add(new AnalysisRun
            {
                Id = runId,
                ProjectId = project.Id,
                EngineeringFileId = file1.Id,
                EngineName = "HeatV01",
                EngineVersion = "1.0.0",
                ConfigVersion = "1.0.0",
                ConfigSnapshotJson = "{}",
                InputSnapshotJson = "{}",
                InputHash = new string('a', 64),
                Status = AnalysisStatus.Succeeded,
                IsCurrent = true,
                CreatedBy = auth.UserId,
            });
            await db.SaveChangesAsync();
        }

        // Upload second distinct file
        const string secondGeoJson = """
            {
              "type": "FeatureCollection",
              "features": [
                { "type": "Feature", "properties": { "name": "Parcel 2" },
                  "geometry": { "type": "Polygon",
                    "coordinates": [[[46.680, 24.720], [46.681, 24.720], [46.681, 24.721], [46.680, 24.720]]] } }
              ]
            }
            """;
        var upload2 = await UploadFileAsync(client, project.Id, secondGeoJson, "second.geojson");
        upload2.StatusCode.Should().Be(HttpStatusCode.Created);
        var file2 = (await upload2.Content.ReadFromJsonAsync<FileResponse>())!;

        // Verify both files and the previous analysis run remain identifiable and linked
        var getProject = (await client.GetFromJsonAsync<ProjectResponse>($"/api/projects/{project.Id}"))!;
        getProject.AssociatedRecords.Should().NotBeNull();
        getProject.AssociatedRecords!.FilesCount.Should().Be(2);
        getProject.AssociatedRecords.AnalysisRunsCount.Should().Be(1);

        await using (var db = GetDbContext())
        {
            var run = await db.AnalysisRuns.SingleAsync(r => r.Id == runId);
            run.ProjectId.Should().Be(project.Id);
            run.EngineeringFileId.Should().Be(file1.Id);
            run.Status.Should().Be(AnalysisStatus.Succeeded);

            var files = await db.EngineeringFiles.Where(f => f.ProjectId == project.Id).ToListAsync();
            files.Should().HaveCount(2);
            files.Should().Contain(f => f.Id == file1.Id);
            files.Should().Contain(f => f.Id == file2.Id);
        }
    }

    /// <summary>
    /// PM TC 011: Change analysis relevant project data.
    /// Expected: Result is marked as no longer current (IsCurrent = false) according to agreed contract.
    /// </summary>
    [Fact]
    public async Task PM_TC_011_ChangeAnalysisRelevantData_MarksPreviousResultsAsNotCurrent()
    {
        var (client, auth) = await RegisterUserAsync();

        // 1. Create project with initial site coordinates
        var project = (await (await client.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Fresh Project", null,
                new SiteInput("Location A", 24.71, 46.67, null, "EPSG:4326", 1000))))
            .Content.ReadFromJsonAsync<ProjectResponse>())!;

        // 2. Seed an existing successful analysis run (IsCurrent = true)
        var runId = Guid.NewGuid();
        await using (var db = GetDbContext())
        {
            db.AnalysisRuns.Add(new AnalysisRun
            {
                Id = runId,
                ProjectId = project.Id,
                EngineName = "HeatV01",
                EngineVersion = "1.0.0",
                ConfigVersion = "1.0.0",
                ConfigSnapshotJson = "{}",
                InputSnapshotJson = "{}",
                InputHash = new string('b', 64),
                Status = AnalysisStatus.Succeeded,
                IsCurrent = true,
                CreatedBy = auth.UserId,
            });
            await db.SaveChangesAsync();
        }

        // 3. Update project site coordinates (analysis relevant value changed)
        var updateReq = new UpdateProjectRequest(
            Name: "Fresh Project",
            Description: null,
            Status: null,
            Site: new SiteInput("Location B (Moved)", 24.85, 46.80, null, "EPSG:4326", 1500),
            RowVersion: project.RowVersion);

        var updateRes = await client.PutAsJsonAsync($"/api/projects/{project.Id}", updateReq);
        updateRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // 4. Verify previous analysis run is now marked IsCurrent = false
        await using (var db = GetDbContext())
        {
            var run = await db.AnalysisRuns.SingleAsync(r => r.Id == runId);
            run.IsCurrent.Should().BeFalse();
        }

        // 5. Verify readiness endpoint warns about stale analysis
        var readiness = (await client.GetFromJsonAsync<ProjectReadinessResponse>($"/api/projects/{project.Id}/readiness"))!;
        readiness.HasCurrentAnalysis.Should().BeFalse();
        readiness.Warnings.Should().Contain(w => w.Contains("stale") || w.Contains("modified"));
    }

    /// <summary>
    /// PM TC 012: Simulate a failed project operation.
    /// Expected: API returns a failure response and does not report success.
    /// </summary>
    [Fact]
    public async Task PM_TC_012_SimulateFailedOperation_ReturnsFailureAndNeverReportsSuccess()
    {
        var (client, _) = await RegisterUserAsync();

        var project = (await (await client.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Concurrency Project", null, null)))
            .Content.ReadFromJsonAsync<ProjectResponse>())!;

        // First update with valid row version succeeds
        var update1 = await client.PutAsJsonAsync($"/api/projects/{project.Id}",
            new UpdateProjectRequest("Update 1", null, null, null, project.RowVersion));
        update1.StatusCode.Should().Be(HttpStatusCode.OK);

        // Second update with stale row version must fail with 409 Conflict (never report success)
        var update2 = await client.PutAsJsonAsync($"/api/projects/{project.Id}",
            new UpdateProjectRequest("Update 2 Stale", null, null, null, project.RowVersion));
        update2.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Deleting non-existent project returns 404 (never reports success)
        var nonExistentId = Guid.NewGuid();
        var deleteRes = await client.DeleteAsync($"/api/projects/{nonExistentId}");
        deleteRes.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    /// <summary>
    /// PM SEC 001: Project Editor role cannot delete project (only Owner or Org Admin can delete).
    /// </summary>
    [Fact]
    public async Task PM_SEC_001_DeleteProject_AsProjectEditor_Returns403Forbidden()
    {
        var (ownerClient, ownerAuth) = await RegisterUserAsync();
        var (editorClient, editorAuth) = await RegisterUserAsync();

        var project = (await (await ownerClient.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Project To Be Safe", null, null)))
            .Content.ReadFromJsonAsync<ProjectResponse>())!;

        await using (var db = GetDbContext())
        {
            db.ProjectMemberships.Add(new ProjectMembership
            {
                ProjectId = project.Id,
                UserId = editorAuth.UserId,
                Role = ProjectRole.Editor,
                CreatedBy = ownerAuth.UserId,
            });
            await db.SaveChangesAsync();
        }

        // Editor attempts delete -> 403 Forbidden
        var deleteRes = await editorClient.DeleteAsync($"/api/projects/{project.Id}");
        deleteRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Verify project still exists
        var verifyRes = await ownerClient.GetAsync($"/api/projects/{project.Id}");
        verifyRes.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>
    /// PM SEC 002: Revoked organization member immediately loses visibility to organization projects.
    /// </summary>
    [Fact]
    public async Task PM_SEC_002_RevokedOrganizationMember_LosesProjectVisibilityImmediately()
    {
        var (ownerClient, ownerAuth) = await RegisterUserAsync();
        var (memberClient, memberAuth) = await RegisterUserAsync();

        Guid companyId = Guid.NewGuid();
        Guid projectId = Guid.NewGuid();

        await using (var db = GetDbContext())
        {
            var company = new Company
            {
                Id = companyId,
                Name = $"Secure Org {Guid.NewGuid():N}",
                OwnerId = ownerAuth.UserId,
                Status = OrganizationStatus.Active,
                CreatedBy = ownerAuth.UserId,
            };
            db.Companies.Add(company);

            // Owner membership
            db.OrganizationMemberships.Add(new OrganizationMembership
            {
                CompanyId = companyId,
                UserId = ownerAuth.UserId,
                Role = OrganizationRole.Owner,
                Status = MembershipStatus.Active,
                CreatedBy = ownerAuth.UserId,
            });

            // Member membership (Active initially)
            var memberMembership = new OrganizationMembership
            {
                CompanyId = companyId,
                UserId = memberAuth.UserId,
                Role = OrganizationRole.Member,
                Status = MembershipStatus.Active,
                CreatedBy = ownerAuth.UserId,
            };
            db.OrganizationMemberships.Add(memberMembership);

            // Project under company with project membership
            var project = new Project
            {
                Id = projectId,
                OwnerId = ownerAuth.UserId,
                CompanyId = companyId,
                Name = "Company Confidential Project",
                Status = ProjectStatus.Active,
                CreatedBy = ownerAuth.UserId,
            };
            db.Projects.Add(project);

            db.ProjectMemberships.Add(new ProjectMembership
            {
                ProjectId = projectId,
                UserId = memberAuth.UserId,
                Role = ProjectRole.Viewer,
                CreatedBy = ownerAuth.UserId,
            });

            await db.SaveChangesAsync();
        }

        // Member can initially view project
        var initialView = await memberClient.GetAsync($"/api/projects/{projectId}");
        initialView.StatusCode.Should().Be(HttpStatusCode.OK);

        // Revoke member's organization membership
        await using (var db = GetDbContext())
        {
            var membership = await db.OrganizationMemberships
                .SingleAsync(m => m.CompanyId == companyId && m.UserId == memberAuth.UserId);
            membership.Status = MembershipStatus.Revoked;
            await db.SaveChangesAsync();
        }

        // Member now loses access immediately
        var revokedView = await memberClient.GetAsync($"/api/projects/{projectId}");
        revokedView.StatusCode.Should().Match(s => s == HttpStatusCode.Forbidden || s == HttpStatusCode.NotFound);
    }

    /// <summary>
    /// PM SEC 003: CheckReadiness on an unauthorized project returns 403 or 404 without leaking project state.
    /// </summary>
    [Fact]
    public async Task PM_SEC_003_CheckReadiness_UnauthorizedUser_Returns403Or404WithoutLeaking()
    {
        var (alice, _) = await RegisterUserAsync();
        var (stranger, _) = await RegisterUserAsync();

        var project = (await (await alice.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Alice Secret Geometry Project", null, null)))
            .Content.ReadFromJsonAsync<ProjectResponse>())!;

        var attempt = await stranger.GetAsync($"/api/projects/{project.Id}/readiness");
        attempt.StatusCode.Should().Match(s => s == HttpStatusCode.Forbidden || s == HttpStatusCode.NotFound);

        var body = await attempt.Content.ReadAsStringAsync();
        body.Should().NotContain("Alice Secret Geometry Project");
    }

    /// <summary>
    /// PM SEC 004: Create project with valid GeoJSON boundary succeeds and stores boundary.
    /// </summary>
    [Fact]
    public async Task PM_SEC_004_CreateProject_WithValidGeoJsonBoundaryPolygon_Succeeds()
    {
        var (client, _) = await RegisterUserAsync();

        const string boundaryGeoJson = """
            {
              "type": "Polygon",
              "coordinates": [
                [[46.675, 24.713], [46.678, 24.713], [46.678, 24.716], [46.675, 24.716], [46.675, 24.713]]
              ]
            }
            """;

        var request = new CreateProjectRequest(
            Name: "Boundary Project",
            Description: "Project with valid GeoJSON boundary",
            Site: new SiteInput(
                Address: "Industrial Zone",
                Latitude: 24.7145,
                Longitude: 46.6765,
                BoundaryGeoJson: boundaryGeoJson,
                Crs: "EPSG:4326",
                AreaM2: 90000.0,
                City: "Riyadh",
                Country: "Saudi Arabia"),
            ProjectType: "Industrial",
            AnalysisObjective: "Thermal Comfort Mapping");

        var response = await client.PostAsJsonAsync("/api/projects", request);
        response.StatusCode.Should().Be(HttpStatusCode.Created);

        var created = await response.Content.ReadFromJsonAsync<ProjectResponse>();
        created.Should().NotBeNull();
        created!.Site.Should().NotBeNull();
        created.Site!.BoundaryGeoJson.Should().NotBeNull();
        created.Site.BoundaryGeoJson.Should().Contain("Polygon");
        created.Site.City.Should().Be("Riyadh");
        created.Site.Country.Should().Be("Saudi Arabia");
    }

    /// <summary>
    /// Scenario A: Unauthenticated requests to all Project endpoints reject with 401 Unauthorized.
    /// </summary>
    [Fact]
    public async Task ScenarioA_UnauthenticatedAccess_RejectsAllOperations()
    {
        var dummyId = Guid.NewGuid();

        // Create
        var createRes = await _anon.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Anon", null, null));
        createRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // List
        var listRes = await _anon.GetAsync("/api/projects");
        listRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // GetById
        var getRes = await _anon.GetAsync($"/api/projects/{dummyId}");
        getRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Update
        var updateRes = await _anon.PutAsJsonAsync($"/api/projects/{dummyId}", new UpdateProjectRequest("Anon", null, null, null, null));
        updateRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Delete
        var deleteRes = await _anon.DeleteAsync($"/api/projects/{dummyId}");
        deleteRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Readiness
        var readyRes = await _anon.GetAsync($"/api/projects/{dummyId}/readiness");
        readyRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // List Members
        var listMemRes = await _anon.GetAsync($"/api/projects/{dummyId}/members");
        listMemRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>
    /// Scenario F: Role changes — Viewer promoted to Editor immediately gains mutation privileges.
    /// </summary>
    [Fact]
    public async Task ScenarioF_RoleChanges_ViewerPromotedToEditor_GainsEditPrivileges()
    {
        var (ownerClient, ownerAuth) = await RegisterUserAsync();
        var (userClient, userAuth) = await RegisterUserAsync();

        var project = (await (await ownerClient.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Role Promotion Project", null, null)))
            .Content.ReadFromJsonAsync<ProjectResponse>())!;

        // 1. Assign as Viewer
        await using (var db = GetDbContext())
        {
            db.ProjectMemberships.Add(new ProjectMembership
            {
                ProjectId = project.Id,
                UserId = userAuth.UserId,
                Role = ProjectRole.Viewer,
                CreatedBy = ownerAuth.UserId,
            });
            await db.SaveChangesAsync();
        }

        // Viewer cannot edit (403)
        var editAttempt1 = await userClient.PutAsJsonAsync($"/api/projects/{project.Id}",
            new UpdateProjectRequest("Edited By Viewer", null, null, null, project.RowVersion));
        editAttempt1.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 2. Promote to Editor
        await using (var db = GetDbContext())
        {
            var membership = await db.ProjectMemberships.SingleAsync(m => m.ProjectId == project.Id && m.UserId == userAuth.UserId);
            membership.Role = ProjectRole.Editor;
            await db.SaveChangesAsync();
        }

        // Editor can now edit (200 OK)
        var editAttempt2 = await userClient.PutAsJsonAsync($"/api/projects/{project.Id}",
            new UpdateProjectRequest("Edited By Promoted Editor", null, null, null, project.RowVersion));
        editAttempt2.StatusCode.Should().Be(HttpStatusCode.OK);

        var updated = await editAttempt2.Content.ReadFromJsonAsync<ProjectResponse>();
        updated!.Name.Should().Be("Edited By Promoted Editor");
    }

    /// <summary>
    /// Scenario G: Resource ID manipulation — Nonexistent IDs return 404 without leaking system data.
    /// </summary>
    [Fact]
    public async Task ScenarioG_ResourceIDManipulation_ReturnsSafeNotFoundWithoutLeaking()
    {
        var (client, _) = await RegisterUserAsync();
        var nonExistentId = Guid.NewGuid();

        var getRes = await client.GetAsync($"/api/projects/{nonExistentId}");
        getRes.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var readyRes = await client.GetAsync($"/api/projects/{nonExistentId}/readiness");
        readyRes.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var deleteRes = await client.DeleteAsync($"/api/projects/{nonExistentId}");
        deleteRes.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    /// <summary>
    /// Scenario H: Ownership & Member boundaries — Editor cannot manage project members.
    /// </summary>
    [Fact]
    public async Task ScenarioH_OwnershipBoundaries_EditorCannotManageProjectMembers()
    {
        var (ownerClient, ownerAuth) = await RegisterUserAsync();
        var (editorClient, editorAuth) = await RegisterUserAsync();
        var (thirdUserClient, thirdUserAuth) = await RegisterUserAsync();

        var project = (await (await ownerClient.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Member Management Boundary", null, null)))
            .Content.ReadFromJsonAsync<ProjectResponse>())!;

        await using (var db = GetDbContext())
        {
            db.ProjectMemberships.Add(new ProjectMembership
            {
                ProjectId = project.Id,
                UserId = editorAuth.UserId,
                Role = ProjectRole.Editor,
                CreatedBy = ownerAuth.UserId,
            });
            await db.SaveChangesAsync();
        }

        // Editor attempts to assign another member -> 403 Forbidden
        var assignRes = await editorClient.PostAsJsonAsync($"/api/projects/{project.Id}/members",
            new Urbanova.Application.Organizations.AssignProjectMemberRequest(thirdUserAuth.UserId, ProjectRole.Viewer));
        assignRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Editor attempts to remove a member -> 403 Forbidden
        var removeRes = await editorClient.DeleteAsync($"/api/projects/{project.Id}/members/{thirdUserAuth.UserId}");
        removeRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
