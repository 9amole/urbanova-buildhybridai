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
/// Comprehensive End-to-End verification of Module 2 (Project Management) and
/// Module 1 (Authentication, Accounts & Permissions) Integration according to
/// URBANOVA Module 2 Final Readiness Audit Section 10.
/// </summary>
[Collection(IntegrationDbCollection.Name)]
public sealed class Module2EndToEndWorkflowTests : IntegrationDbTestBase
{
    private const string SiteGeoJson = """
        {
          "type": "FeatureCollection",
          "features": [
            { "type": "Feature", "properties": { "name": "Parcel 1" },
              "geometry": { "type": "Polygon",
                "coordinates": [[[46.675, 24.713], [46.678, 24.713], [46.678, 24.716], [46.675, 24.716], [46.675, 24.713]]] } }
          ]
        }
        """;

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _anon = null!;

    public Module2EndToEndWorkflowTests(IntegrationDbFixture fixture) : base(fixture)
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

    private AppDbContext GetDbContext() =>
        _factory.Services.CreateScope().ServiceProvider.GetRequiredService<AppDbContext>();

    private async Task<(HttpClient Client, AuthResponse Auth)> RegisterAndLoginUserAsync(string email, string password = "Str0ng!Pass1")
    {
        var regRes = await _anon.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, password, null));
        regRes.StatusCode.Should().Be(HttpStatusCode.Created);

        var loginRes = await _anon.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));
        loginRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = (await loginRes.Content.ReadFromJsonAsync<AuthResponse>())!;

        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return (client, auth);
    }

    [Fact]
    public async Task CompleteEndToEnd_Module1AndModule2_Workflow_Succeeds()
    {
        // 1. Register User A & Obtain valid token via login
        var emailA = $"audit-owner-{Guid.NewGuid():N}@example.com";
        var (clientA, authA) = await RegisterAndLoginUserAsync(emailA);
        authA.AccessToken.Should().NotBeNullOrWhiteSpace();

        // 2. Create Project with site coordinates and boundary
        var createProjectReq = new CreateProjectRequest(
            Name: "E2E Urban Innovation Hub",
            Description: "Flagship smart-city project with high-density greenery",
            Site: new SiteInput(
                Address: "Innovation Boulevard 42",
                Latitude: 24.7150,
                Longitude: 46.6770,
                BoundaryGeoJson: SiteGeoJson,
                Crs: "EPSG:4326",
                AreaM2: 50000.0,
                City: "Riyadh",
                Country: "Saudi Arabia"),
            ProjectType: "Smart District",
            AnalysisObjective: "Urban Heat Mitigation & Shade Optimization");

        var createRes = await clientA.PostAsJsonAsync("/api/projects", createProjectReq);
        createRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var project = (await createRes.Content.ReadFromJsonAsync<ProjectResponse>())!;
        project.Id.Should().NotBeEmpty();
        project.Name.Should().Be("E2E Urban Innovation Hub");
        project.ProjectType.Should().Be("Smart District");
        project.AnalysisObjective.Should().Be("Urban Heat Mitigation & Shade Optimization");
        project.Site.Should().NotBeNull();
        project.Site!.City.Should().Be("Riyadh");
        project.Site.Country.Should().Be("Saudi Arabia");

        // 3. Retrieve Project
        var getRes = await clientA.GetAsync($"/api/projects/{project.Id}");
        getRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var fetched = (await getRes.Content.ReadFromJsonAsync<ProjectResponse>())!;
        fetched.Id.Should().Be(project.Id);
        fetched.AssociatedRecords.Should().NotBeNull();
        fetched.AssociatedRecords!.FilesCount.Should().Be(0);

        // 4. Verify Project Readiness (Initially missing validated engineering file)
        var readyRes1 = await clientA.GetAsync($"/api/projects/{project.Id}/readiness");
        readyRes1.StatusCode.Should().Be(HttpStatusCode.OK);
        var readiness1 = (await readyRes1.Content.ReadFromJsonAsync<ProjectReadinessResponse>())!;
        readiness1.IsReady.Should().BeFalse();
        readiness1.HasValidSite.Should().BeTrue();
        readiness1.HasValidFile.Should().BeFalse();
        readiness1.MissingInputs.Should().Contain(m => m.Contains("engineering file"));

        // 5. Upload Valid Engineering File
        using (var multipart = new MultipartFormDataContent())
        {
            var fileContent = new ByteArrayContent(Encoding.UTF8.GetBytes(SiteGeoJson));
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/geo+json");
            multipart.Add(fileContent, "file", "site_plan.geojson");

            var uploadRes = await clientA.PostAsync($"/api/projects/{project.Id}/files", multipart);
            uploadRes.StatusCode.Should().Be(HttpStatusCode.Created);
            var fileResp = (await uploadRes.Content.ReadFromJsonAsync<FileResponse>())!;
            fileResp.ValidationStatus.Should().Be("Valid");
        }

        // 6. Verify Readiness is now Ready!
        var readyRes2 = await clientA.GetAsync($"/api/projects/{project.Id}/readiness");
        var readiness2 = (await readyRes2.Content.ReadFromJsonAsync<ProjectReadinessResponse>())!;
        readiness2.IsReady.Should().BeTrue();
        readiness2.HasValidSite.Should().BeTrue();
        readiness2.HasValidFile.Should().BeTrue();
        readiness2.MissingInputs.Should().BeEmpty();

        // 7. Seed an active AnalysisRun (IsCurrent = true)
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
                InputHash = new string('f', 64),
                Status = AnalysisStatus.Succeeded,
                IsCurrent = true,
                CreatedBy = authA.UserId,
            });
            await db.SaveChangesAsync();
        }

        // 8. Verify readiness now detects current analysis
        var readyRes3 = await clientA.GetAsync($"/api/projects/{project.Id}/readiness");
        var readiness3 = (await readyRes3.Content.ReadFromJsonAsync<ProjectReadinessResponse>())!;
        readiness3.HasCurrentAnalysis.Should().BeTrue();

        // 9. Unauthorized Access by Stranger (User B) is rejected without leaking data
        var emailB = $"audit-stranger-{Guid.NewGuid():N}@example.com";
        var (clientB, _) = await RegisterAndLoginUserAsync(emailB);

        var unauthorizedGet = await clientB.GetAsync($"/api/projects/{project.Id}");
        unauthorizedGet.StatusCode.Should().Match(s => s == HttpStatusCode.NotFound || s == HttpStatusCode.Forbidden);
        (await unauthorizedGet.Content.ReadAsStringAsync()).Should().NotContain("E2E Urban Innovation Hub");

        var unauthorizedReady = await clientB.GetAsync($"/api/projects/{project.Id}/readiness");
        unauthorizedReady.StatusCode.Should().Match(s => s == HttpStatusCode.NotFound || s == HttpStatusCode.Forbidden);

        var unauthorizedPut = await clientB.PutAsJsonAsync($"/api/projects/{project.Id}",
            new UpdateProjectRequest("Hacked Project", null, null, null, project.RowVersion));
        unauthorizedPut.StatusCode.Should().Match(s => s == HttpStatusCode.NotFound || s == HttpStatusCode.Forbidden);

        // 10. Role-based Access: Assign User C as Project Viewer
        var emailC = $"audit-viewer-{Guid.NewGuid():N}@example.com";
        var (clientC, authC) = await RegisterAndLoginUserAsync(emailC);

        await using (var db = GetDbContext())
        {
            db.ProjectMemberships.Add(new ProjectMembership
            {
                ProjectId = project.Id,
                UserId = authC.UserId,
                Role = ProjectRole.Viewer,
                CreatedBy = authA.UserId,
            });
            await db.SaveChangesAsync();
        }

        // Viewer can view
        var viewerGet = await clientC.GetAsync($"/api/projects/{project.Id}");
        viewerGet.StatusCode.Should().Be(HttpStatusCode.OK);

        // Viewer cannot mutate (403 Forbidden)
        var viewerPut = await clientC.PutAsJsonAsync($"/api/projects/{project.Id}",
            new UpdateProjectRequest("Viewer Modified Project", null, null, null, project.RowVersion));
        viewerPut.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 11. Analysis Stale Invalidation: User A modifies project coordinates
        var updateReq = new UpdateProjectRequest(
            Name: "E2E Urban Innovation Hub - Phase 2",
            Description: "Expanded site boundary",
            Status: "Active",
            Site: new SiteInput(
                Address: "Innovation Boulevard 50",
                Latitude: 24.7200, // Modified latitude
                Longitude: 46.6800, // Modified longitude
                BoundaryGeoJson: SiteGeoJson,
                Crs: "EPSG:4326",
                AreaM2: 60000.0,
                City: "Riyadh",
                Country: "Saudi Arabia"),
            RowVersion: project.RowVersion);

        var updateRes = await clientA.PutAsJsonAsync($"/api/projects/{project.Id}", updateReq);
        updateRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // Verify in DB that the previous analysis run is now stale (IsCurrent = false)
        await using (var db = GetDbContext())
        {
            var run = await db.AnalysisRuns.SingleAsync(r => r.Id == runId);
            run.IsCurrent.Should().BeFalse();
        }

        // Verify readiness endpoint reports analysis is stale
        var readyRes4 = await clientA.GetAsync($"/api/projects/{project.Id}/readiness");
        var readiness4 = (await readyRes4.Content.ReadFromJsonAsync<ProjectReadinessResponse>())!;
        readiness4.HasCurrentAnalysis.Should().BeFalse();
        readiness4.Warnings.Should().Contain(w => w.Contains("stale") || w.Contains("modified"));

        // 12. Deletion: Atomic cascade restricted delete
        var deleteRes = await clientA.DeleteAsync($"/api/projects/{project.Id}");
        deleteRes.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Project and its site, runs, files are safely removed without foreign key violations
        await using (var db = GetDbContext())
        {
            (await db.Projects.AnyAsync(p => p.Id == project.Id)).Should().BeFalse();
            (await db.Sites.AnyAsync(s => s.ProjectId == project.Id)).Should().BeFalse();
            (await db.EngineeringFiles.AnyAsync(f => f.ProjectId == project.Id)).Should().BeFalse();
            (await db.AnalysisRuns.AnyAsync(r => r.ProjectId == project.Id)).Should().BeFalse();
        }
    }
}
