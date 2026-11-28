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
/// Module 3 End-to-End Workflow Test:
/// Executes a realistic 18-step live integration pipeline validating the full lifecycle of
/// input processing, validation, geometry extraction, spatial reference validation,
/// deduplication, multi-tenancy & RBAC guards, and downstream Analysis Engine consumption.
/// </summary>
[Collection(IntegrationDbCollection.Name)]
public sealed class Module3EndToEndWorkflowTests : IntegrationDbTestBase
{
    private const string DistrictGeoJson = """
        {
          "type": "FeatureCollection",
          "crs": { "type": "name", "properties": { "name": "EPSG:4326" } },
          "features": [
            {
              "type": "Feature",
              "properties": { "name": "Building Block 1", "use": "Residential" },
              "geometry": {
                "type": "Polygon",
                "coordinates": [[[31.450, 30.020], [31.455, 30.020], [31.455, 30.025], [31.450, 30.025], [31.450, 30.020]]]
              }
            },
            {
              "type": "Feature",
              "properties": { "name": "Building Block 2", "use": "Commercial" },
              "geometry": {
                "type": "Polygon",
                "coordinates": [[[31.460, 30.020], [31.465, 30.020], [31.465, 30.025], [31.460, 30.025], [31.460, 30.020]]]
              }
            }
          ]
        }
        """;

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _anon = null!;

    public Module3EndToEndWorkflowTests(IntegrationDbFixture fixture) : base(fixture)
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
    public async Task Module3_Complete_EndToEnd_Lifecycle_Workflow_Succeeds()
    {
        // -------------------------------------------------------------------------
        // STEP 1: User Onboarding (Owner, Viewer, External Tenant)
        // -------------------------------------------------------------------------
        var (ownerClient, ownerAuth) = await RegisterUserAsync("owner-m3");
        var (viewerClient, viewerAuth) = await RegisterUserAsync("viewer-m3");
        var (externalClient, _) = await RegisterUserAsync("external-m3");

        // -------------------------------------------------------------------------
        // STEP 2: Create Project with Defined Site
        // -------------------------------------------------------------------------
        var projRes = await ownerClient.PostAsJsonAsync("/api/projects", new CreateProjectRequest(
            Name: "New Cairo Mixed-Use District",
            Description: "Module 3 E2E Integration Pipeline Project",
            Site: new SiteInput(
                Address: "Plot 44, New Cairo",
                City: "Cairo",
                Country: "Egypt",
                Latitude: 30.022,
                Longitude: 31.455,
                Crs: "EPSG:4326",
                AreaM2: 50000.0,
                BoundaryGeoJson: "{\"type\":\"Polygon\",\"coordinates\":[[[31.448,30.018],[31.470,30.018],[31.470,30.030],[31.448,30.030],[31.448,30.018]]]}"
            ),
            ProjectType: "MixedUse",
            AnalysisObjective: "Thermal Comfort & Microclimate"
        ));
        projRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var project = (await projRes.Content.ReadFromJsonAsync<ProjectResponse>())!;

        // -------------------------------------------------------------------------
        // STEP 3: Assign Viewer to Project
        // -------------------------------------------------------------------------
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.ProjectMemberships.Add(new ProjectMembership
            {
                ProjectId = project.Id,
                UserId = viewerAuth.UserId,
                Role = ProjectRole.Viewer,
                CreatedBy = ownerAuth.UserId,
            });
            await db.SaveChangesAsync();
        }

        // -------------------------------------------------------------------------
        // STEP 4: Initial Readiness Check (Site defined, but no engineering files yet)
        // -------------------------------------------------------------------------
        var readiness1 = await ownerClient.GetFromJsonAsync<ProjectReadinessResponse>($"/api/projects/{project.Id}/readiness");
        readiness1.Should().NotBeNull();
        readiness1!.HasValidSite.Should().BeTrue();
        readiness1.HasValidFile.Should().BeFalse();
        readiness1.IsReady.Should().BeFalse();
        readiness1.MissingInputs.Should().Contain(m => m.Contains("engineering file"));

        // -------------------------------------------------------------------------
        // STEP 5: Cross-Tenant Isolation Guard
        // -------------------------------------------------------------------------
        using var extMultipart = new MultipartFormDataContent
        {
            { new ByteArrayContent(Encoding.UTF8.GetBytes(DistrictGeoJson)), "file", "hack.geojson" }
        };
        var extUpload = await externalClient.PostAsync($"/api/projects/{project.Id}/files", extMultipart);
        extUpload.StatusCode.Should().Match(s => s == HttpStatusCode.NotFound || s == HttpStatusCode.Forbidden);

        // -------------------------------------------------------------------------
        // STEP 6: Viewer Modification Guard (Viewers cannot upload files)
        // -------------------------------------------------------------------------
        using var viewerMultipart = new MultipartFormDataContent
        {
            { new ByteArrayContent(Encoding.UTF8.GetBytes(DistrictGeoJson)), "file", "viewer.geojson" }
        };
        var viewerUpload = await viewerClient.PostAsync($"/api/projects/{project.Id}/files", viewerMultipart);
        viewerUpload.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // -------------------------------------------------------------------------
        // STEP 7: Unsupported Format Rejection (.dxf)
        // -------------------------------------------------------------------------
        using var unsupportedMultipart = new MultipartFormDataContent
        {
            { new ByteArrayContent(Encoding.UTF8.GetBytes("DXF_DUMMY_BINARY")), "file", "plan.dxf" }
        };
        var unsupportedRes = await ownerClient.PostAsync($"/api/projects/{project.Id}/files", unsupportedMultipart);
        unsupportedRes.StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);
        (await unsupportedRes.Content.ReadAsStringAsync()).Should().Contain("UNSUPPORTED_FORMAT");

        // -------------------------------------------------------------------------
        // STEP 8: Corrupted Content Rejection (Status recorded as Invalid)
        // -------------------------------------------------------------------------
        using var corruptMultipart = new MultipartFormDataContent
        {
            { new ByteArrayContent(Encoding.UTF8.GetBytes("{\"type\":\"NotValid\"}")), "file", "broken.geojson" }
        };
        var corruptRes = await ownerClient.PostAsync($"/api/projects/{project.Id}/files", corruptMultipart);
        corruptRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // -------------------------------------------------------------------------
        // STEP 9: Re-validation of Corrupted File Retains Invalid Status Without Duplicate
        // -------------------------------------------------------------------------
        var filesAfterCorrupt = await ownerClient.GetFromJsonAsync<FileResponse[]>($"/api/projects/{project.Id}/files");
        filesAfterCorrupt.Should().HaveCount(1);
        var invalidFile = filesAfterCorrupt![0];
        invalidFile.ValidationStatus.Should().Be("Invalid");

        var retryRes = await ownerClient.PostAsync($"/api/files/{invalidFile.Id}/validate", null);
        retryRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Delete invalid file to clean up for valid upload
        var cleanupRes = await ownerClient.DeleteAsync($"/api/files/{invalidFile.Id}");
        cleanupRes.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // -------------------------------------------------------------------------
        // STEP 10: Valid GeoJSON Upload (FeatureCollection with 2 Polygons)
        // -------------------------------------------------------------------------
        using var validMultipart = new MultipartFormDataContent
        {
            { new ByteArrayContent(Encoding.UTF8.GetBytes(DistrictGeoJson)), "file", "district.geojson" }
        };
        var validRes = await ownerClient.PostAsync($"/api/projects/{project.Id}/files", validMultipart);
        validRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var validFile = (await validRes.Content.ReadFromJsonAsync<FileResponse>())!;
        validFile.ValidationStatus.Should().Be("Valid");
        validFile.Metadata!.Value.GetProperty("featureCount").GetInt32().Should().Be(2);

        // -------------------------------------------------------------------------
        // STEP 11: Content Deduplication Rejection (409 Conflict)
        // -------------------------------------------------------------------------
        using var dupMultipart = new MultipartFormDataContent
        {
            { new ByteArrayContent(Encoding.UTF8.GetBytes(DistrictGeoJson)), "file", "district_copy.geojson" }
        };
        var dupRes = await ownerClient.PostAsync($"/api/projects/{project.Id}/files", dupMultipart);
        dupRes.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // -------------------------------------------------------------------------
        // STEP 12: Project Readiness Re-Evaluation (Now Ready!)
        // -------------------------------------------------------------------------
        var readiness2 = await ownerClient.GetFromJsonAsync<ProjectReadinessResponse>($"/api/projects/{project.Id}/readiness");
        readiness2.Should().NotBeNull();
        readiness2!.HasValidSite.Should().BeTrue();
        readiness2.HasValidFile.Should().BeTrue();
        readiness2.IsReady.Should().BeTrue();
        readiness2.MissingInputs.Should().BeEmpty();
        readiness2.AvailableFiles.Should().ContainSingle(f => f.Id == validFile.Id && f.ValidationStatus == "Valid");

        // -------------------------------------------------------------------------
        // STEP 13: Usable Geometry Extraction
        // -------------------------------------------------------------------------
        var extractRes = await ownerClient.PostAsync($"/api/files/{validFile.Id}/extract-geometry", null);
        extractRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var geo = (await extractRes.Content.ReadFromJsonAsync<GeometryResponse>())!;
        geo.FileId.Should().Be(validFile.Id);
        geo.PolygonCount.Should().Be(2);
        geo.TotalArea.Should().BeGreaterThan(0);
        geo.Crs.Should().Be("EPSG:4326");

        // -------------------------------------------------------------------------
        // STEP 14: Downstream Environmental Analysis Execution
        // -------------------------------------------------------------------------
        var analysisRes = await ownerClient.PostAsJsonAsync($"/api/projects/{project.Id}/analysis",
            new AnalyzeRequest(validFile.Id, []));
        analysisRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var run = (await analysisRes.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        run.Status.Should().Be(AnalysisStatus.Succeeded.ToString());
        run.FileId.Should().Be(validFile.Id);
        run.Values.Should().HaveCount(2);

        // -------------------------------------------------------------------------
        // STEP 15: Viewer Read Access (Permitted to view file details & list)
        // -------------------------------------------------------------------------
        var viewerGet = await viewerClient.GetAsync($"/api/files/{validFile.Id}");
        viewerGet.StatusCode.Should().Be(HttpStatusCode.OK);

        var viewerList = await viewerClient.GetFromJsonAsync<FileResponse[]>($"/api/projects/{project.Id}/files");
        viewerList.Should().ContainSingle(f => f.Id == validFile.Id);

        // -------------------------------------------------------------------------
        // STEP 16: Viewer Delete Rejection (Forbidden)
        // -------------------------------------------------------------------------
        var viewerDelete = await viewerClient.DeleteAsync($"/api/files/{validFile.Id}");
        viewerDelete.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // -------------------------------------------------------------------------
        // STEP 17: Owner File Deletion
        // -------------------------------------------------------------------------
        var ownerDelete = await ownerClient.DeleteAsync($"/api/files/{validFile.Id}");
        ownerDelete.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // -------------------------------------------------------------------------
        // STEP 18: Post-Deletion Verification & Historical Analysis Preservation
        // -------------------------------------------------------------------------
        var getPostDelete = await ownerClient.GetAsync($"/api/files/{validFile.Id}");
        getPostDelete.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Verify in database that historical AnalysisRun still exists with input snapshot intact
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var dbRun = await db.AnalysisRuns.SingleAsync(r => r.Id == run.RunId);
            dbRun.Status.Should().Be(AnalysisStatus.Succeeded);
            dbRun.InputSnapshotJson.Should().Contain(validFile.HashSha256);
            // FileId in AnalysisRuns table becomes null due to OnDelete SetNull
            dbRun.EngineeringFileId.Should().BeNull();
        }
    }
}
