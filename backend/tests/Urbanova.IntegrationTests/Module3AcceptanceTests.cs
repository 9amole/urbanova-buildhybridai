using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Urbanova.Application.Analysis;
using Urbanova.Application.Auth;
using Urbanova.Application.EngineeringFiles;
using Urbanova.Application.Projects;
using Urbanova.Domain;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Auth.Ownership;
using Urbanova.Infrastructure.FileProcessing;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Module 3 Acceptance Test Suite: Verifies IP FR 001 through IP FR 009,
/// Business Rules BR 01 through BR 07, and Acceptance Scenarios IP TC 001 through IP TC 016.
/// Runs against LocalDB test database with full authorization, persistence, and pipeline integration.
/// </summary>
[Collection(IntegrationDbCollection.Name)]
public sealed class Module3AcceptanceTests : IntegrationDbTestBase
{
    private const string ValidGeoJsonWithPolygons = """
        {
          "type": "FeatureCollection",
          "crs": { "type": "name", "properties": { "name": "EPSG:4326" } },
          "features": [
            {
              "type": "Feature",
              "properties": { "name": "Park Lot 1", "zone": "Recreational" },
              "geometry": {
                "type": "Polygon",
                "coordinates": [[[31.45, 30.02], [31.50, 30.02], [31.50, 30.06], [31.45, 30.06], [31.45, 30.02]]]
              }
            }
          ]
        }
        """;

    private const string PointOnlyGeoJson = """
        {
          "type": "FeatureCollection",
          "features": [
            {
              "type": "Feature",
              "properties": { "name": "Sensor 1" },
              "geometry": { "type": "Point", "coordinates": [31.45, 30.02] }
            }
          ]
        }
        """;

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _anon = null!;

    public Module3AcceptanceTests(IntegrationDbFixture fixture) : base(fixture)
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

    private async Task<(HttpClient Client, AuthResponse Auth)> RegisterUserAsync(string prefix = "m3")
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

    private async Task<ProjectResponse> CreateProjectWithSiteAsync(HttpClient client, string name = "M3 Test Project")
    {
        var res = await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest(
            Name: name,
            Description: "Project for Module 3 Verification",
            Site: new SiteInput(
                Address: "New Cairo Sector 1",
                City: "Cairo",
                Country: "Egypt",
                Latitude: 30.02,
                Longitude: 31.45,
                Crs: "EPSG:4326",
                AreaM2: 25000.0,
                BoundaryGeoJson: "{\"type\":\"Polygon\",\"coordinates\":[[[31.44,30.01],[31.51,30.01],[31.51,30.07],[31.44,30.07],[31.44,30.01]]]}"
            ),
            ProjectType: "UrbanPlanning",
            AnalysisObjective: "Heat Mitigation"
        ));
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await res.Content.ReadFromJsonAsync<ProjectResponse>())!;
    }

    private static MultipartFormDataContent CreateMultipart(string content, string fileName, string? contentType = "application/geo+json")
    {
        var part = new ByteArrayContent(Encoding.UTF8.GetBytes(content));
        if (contentType != null)
            part.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        var form = new MultipartFormDataContent { { part, "file", fileName } };
        return form;
    }

    private async Task<HttpResponseMessage> UploadFileAsync(
        HttpClient client, Guid projectId, string content, string fileName = "site.geojson", string? contentType = "application/geo+json")
    {
        using var form = CreateMultipart(content, fileName, contentType);
        return await client.PostAsync($"/api/projects/{projectId}/files", form);
    }

    #region IP TC 001 - Upload Supported File in Enabled Format
    [Fact]
    public async Task IP_TC_001_Upload_ValidFile_InEnabledFormat_AssociatesProjectAndEntersValidState()
    {
        // IP FR 001, BR 01, BR 02: Valid GeoJSON in enabled format
        var (client, auth) = await RegisterUserAsync("tc001");
        var project = await CreateProjectWithSiteAsync(client);

        var res = await UploadFileAsync(client, project.Id, ValidGeoJsonWithPolygons, "site.geojson");
        res.StatusCode.Should().Be(HttpStatusCode.Created);

        var file = (await res.Content.ReadFromJsonAsync<FileResponse>())!;
        file.ProjectId.Should().Be(project.Id);
        file.FileName.Should().Be("site.geojson");
        file.FormatDetected.Should().Be("GeoJSON");
        file.ValidationStatus.Should().Be("Valid");
        file.ValidationErrors.Should().BeEmpty();
        file.HashSha256.Should().HaveLength(64);
        file.Metadata.Should().NotBeNull();
        file.Metadata!.Value.GetProperty("featureCount").GetInt32().Should().Be(1);

        // Verify database persistence
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var dbFile = await db.EngineeringFiles.SingleAsync(f => f.Id == file.Id);
        dbFile.ProjectId.Should().Be(project.Id);
        dbFile.UploadedBy.Should().Be(auth.UserId);
        dbFile.ValidationStatus.Should().Be(FileValidationStatus.Valid);
    }
    #endregion

    #region IP TC 002 - Upload Unsupported Format
    [Theory]
    [InlineData("drawing.dwg", "application/acad")]
    [InlineData("model.ifc", "application/x-step")]
    [InlineData("model.rvt", "application/octet-stream")]
    [InlineData("plan.exe", "application/x-msdownload")]
    public async Task IP_TC_002_Upload_UnsupportedFormat_IsRejectedWithClearExplanation(string fileName, string contentType)
    {
        // IP FR 001, BR 01: Unsupported formats must be rejected with 415 and informative message
        var (client, _) = await RegisterUserAsync("tc002");
        var project = await CreateProjectWithSiteAsync(client);

        var res = await UploadFileAsync(client, project.Id, "BINARY_DATA_DUMMY", fileName, contentType);
        res.StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);

        var body = await res.Content.ReadAsStringAsync();
        body.Should().Contain("UNSUPPORTED_FORMAT");
        body.Should().Contain("GeoJSON");
    }
    #endregion

    #region IP TC 003 - Upload Corrupted or Unreadable File
    [Theory]
    [InlineData("corrupted.geojson", "not json at all { unclosed")]
    [InlineData("truncated.geojson", "{\"type\": \"FeatureCollection\", \"features\": [")]
    public async Task IP_TC_003_Upload_CorruptedOrUnreadableFile_FailsValidationAndNoOutputProduced(string fileName, string content)
    {
        // IP FR 002: Corrupted or unreadable files must fail validation with 422
        var (client, _) = await RegisterUserAsync("tc003");
        var project = await CreateProjectWithSiteAsync(client);

        var res = await UploadFileAsync(client, project.Id, content, fileName);
        res.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        var body = await res.Content.ReadAsStringAsync();
        body.Should().Contain("INVALID_FILE");

        // Verify row is persisted with Invalid status for audit traceability
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await db.EngineeringFiles.SingleAsync(f => f.ProjectId == project.Id);
        row.ValidationStatus.Should().Be(FileValidationStatus.Invalid);
        row.ValidationErrorsJson.Should().NotBeNullOrEmpty();
    }
    #endregion

    #region IP TC 004 - Upload File Exceeding Configured Limit
    [Fact]
    public async Task IP_TC_004_Upload_FileExceedingLimit_IsRejected()
    {
        // IP FR 001, IP FR 002: Oversized uploads must be blocked
        var projectId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var dbOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(TestApp.ConnectionStringFor(TestApp.TestDatabase),
                sql => sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
            .Options;
        await using var db = new AppDbContext(dbOptions);
        db.Projects.Add(new Project { Id = projectId, OwnerId = ownerId, Name = "LimitTest", Status = ProjectStatus.Draft });
        await db.SaveChangesAsync();

        var tempRoot = Path.Combine(Path.GetTempPath(), $"m3-test-limit-{Guid.NewGuid():N}");
        try
        {
            var storageOpts = Options.Create(new FileStorageOptions { RootPath = tempRoot, MaxBytes = 50 });
            var storage = new LocalFileStorage(storageOpts, NullLogger<LocalFileStorage>.Instance);
            var registry = new ProcessorRegistry([new GeoJsonFileProcessor()]);
            var service = new FileService(db, registry, storage, storageOpts, new ProjectAccessChecker(db));

            using var bigStream = new MemoryStream(new byte[51]);
            var act = () => service.UploadAsync(ownerId, projectId, "large.geojson", "application/geo+json", bigStream, 51);
            var ex = await act.Should().ThrowAsync<FileException>();
            ex.Which.ErrorCode.Should().Be("FILE_TOO_LARGE");
        }
        finally
        {
            db.ChangeTracker.Clear();
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }
    #endregion

    #region IP TC 005 - Upload Valid File Containing Extractable Geometry
    [Fact]
    public async Task IP_TC_005_Upload_ValidFile_ContainingExtractableGeometry_ExtractsAndLinksToSource()
    {
        // IP FR 004: Extracts usable geometry and links to original file
        var (client, _) = await RegisterUserAsync("tc005");
        var project = await CreateProjectWithSiteAsync(client);

        var uploadRes = await UploadFileAsync(client, project.Id, ValidGeoJsonWithPolygons);
        var file = (await uploadRes.Content.ReadFromJsonAsync<FileResponse>())!;

        var extractRes = await client.PostAsync($"/api/files/{file.Id}/extract-geometry", null);
        extractRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var geo = (await extractRes.Content.ReadFromJsonAsync<GeometryResponse>())!;
        geo.FileId.Should().Be(file.Id);
        geo.FormatDetected.Should().Be("GeoJSON");
        geo.Crs.Should().Be("EPSG:4326");
        geo.AreaUnit.Should().Be("deg²");
        geo.PolygonCount.Should().Be(1);
        geo.TotalArea.Should().BeGreaterThan(0);
        geo.Polygons[0].Rings.Should().NotBeEmpty();
    }
    #endregion

    #region IP TC 006 - Upload File With No Usable Geometry
    [Fact]
    public async Task IP_TC_006_Upload_FileWithNoUsableGeometry_ExtractionFailsWithClearLimitation()
    {
        // IP FR 004: Valid GeoJSON with only Points has no usable polygon geometry
        var (client, _) = await RegisterUserAsync("tc006");
        var project = await CreateProjectWithSiteAsync(client);

        var uploadRes = await UploadFileAsync(client, project.Id, PointOnlyGeoJson, "points.geojson");
        uploadRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var file = (await uploadRes.Content.ReadFromJsonAsync<FileResponse>())!;
        file.ValidationStatus.Should().Be("Valid");

        var extractRes = await client.PostAsync($"/api/files/{file.Id}/extract-geometry", null);
        extractRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        var body = await extractRes.Content.ReadAsStringAsync();
        body.Should().Contain("GEOMETRY_EXTRACTION_FAILED");
        body.Should().Contain("No polygonal geometries found");
    }
    #endregion

    #region IP TC 007 - Valid Spatial Reference Information Passes
    [Fact]
    public async Task IP_TC_007_Upload_ValidSpatialReferenceInformation_PassesSpatialChecks()
    {
        // IP FR 005, BR 03: Explicit CRS urn:ogc:def:crs:OGC::CRS84 passes
        var (client, _) = await RegisterUserAsync("tc007");
        var project = await CreateProjectWithSiteAsync(client);

        const string geoJsonWithCrs = """
            {
              "type": "FeatureCollection",
              "crs": { "type": "name", "properties": { "name": "urn:ogc:def:crs:OGC::CRS84" } },
              "features": [
                {
                  "type": "Feature",
                  "properties": { "building": "HQ" },
                  "geometry": {
                    "type": "Polygon",
                    "coordinates": [[[31.20, 30.00], [31.25, 30.00], [31.25, 30.05], [31.20, 30.05], [31.20, 30.00]]]
                  }
                }
              ]
            }
            """;

        var res = await UploadFileAsync(client, project.Id, geoJsonWithCrs, "site_crs84.geojson");
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var file = (await res.Content.ReadFromJsonAsync<FileResponse>())!;
        file.ValidationStatus.Should().Be("Valid");
    }
    #endregion

    #region IP TC 008 - Missing or Ambiguous CRS Information
    [Fact]
    public async Task IP_TC_008_Upload_MissingOrAmbiguousCrs_FlagsIssueAndDoesNotGuess()
    {
        // IP FR 005, BR 03: Unknown/ambiguous CRS is flagged and not guessed
        var (client, _) = await RegisterUserAsync("tc008");
        var project = await CreateProjectWithSiteAsync(client);

        const string unknownCrsJson = """
            {
              "type": "FeatureCollection",
              "crs": { "type": "name", "properties": { "name": "ARBITRARY_LOCAL_GRID_99" } },
              "features": [
                {
                  "type": "Feature",
                  "properties": {},
                  "geometry": {
                    "type": "Polygon",
                    "coordinates": [[[10.0, 10.0], [20.0, 10.0], [20.0, 20.0], [10.0, 20.0], [10.0, 10.0]]]
                  }
                }
              ]
            }
            """;

        var res = await UploadFileAsync(client, project.Id, unknownCrsJson, "unknown_crs.geojson");
        res.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        var body = await res.Content.ReadAsStringAsync();
        body.Should().Contain("unsupported or invalid CRS 'ARBITRARY_LOCAL_GRID_99'");
    }
    #endregion

    #region IP TC 009 - Invalid Geographic Coordinates Rejected
    [Fact]
    public async Task IP_TC_009_Provide_InvalidGeographicCoordinates_RejectedOrBlocked()
    {
        // IP FR 005: Coordinates exceeding [-180, 180] or [-90, 90] are rejected
        var (client, _) = await RegisterUserAsync("tc009");
        var project = await CreateProjectWithSiteAsync(client);

        const string outOfBoundsCoordinates = """
            {
              "type": "FeatureCollection",
              "features": [
                {
                  "type": "Feature",
                  "properties": {},
                  "geometry": {
                    "type": "Polygon",
                    "coordinates": [[[250.0, 50.0], [251.0, 50.0], [251.0, 51.0], [250.0, 51.0], [250.0, 50.0]]]
                  }
                }
              ]
            }
            """;

        var res = await UploadFileAsync(client, project.Id, outOfBoundsCoordinates, "invalid_coords.geojson");
        res.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        var body = await res.Content.ReadAsStringAsync();
        body.Should().Contain("outside valid geographic range");
    }
    #endregion

    #region IP TC 010 - File Missing Optional Attribute Continues
    [Fact]
    public async Task IP_TC_010_Upload_FileMissingOptionalAttribute_ProcessingContinues()
    {
        // IP FR 006: Missing optional properties/metadata must not block processing
        var (client, _) = await RegisterUserAsync("tc010");
        var project = await CreateProjectWithSiteAsync(client);

        const string noPropertiesJson = """
            {
              "type": "FeatureCollection",
              "features": [
                {
                  "type": "Feature",
                  "geometry": {
                    "type": "Polygon",
                    "coordinates": [[[31.0, 30.0], [31.1, 30.0], [31.1, 30.1], [31.0, 30.1], [31.0, 30.0]]]
                  }
                }
              ]
            }
            """;

        var res = await UploadFileAsync(client, project.Id, noPropertiesJson, "minimal.geojson");
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var file = (await res.Content.ReadFromJsonAsync<FileResponse>())!;
        file.ValidationStatus.Should().Be("Valid");

        var extractRes = await client.PostAsync($"/api/files/{file.Id}/extract-geometry", null);
        extractRes.StatusCode.Should().Be(HttpStatusCode.OK);
    }
    #endregion

    #region IP TC 011 - File Missing Required Analysis Attribute Blocks Analysis
    [Fact]
    public async Task IP_TC_011_Upload_FileMissingRequiredAnalysisAttribute_AnalysisNotMarkedReady()
    {
        // IP FR 007, BR 04: Points-only file cannot run heat analysis
        var (client, _) = await RegisterUserAsync("tc011");
        var project = await CreateProjectWithSiteAsync(client);

        var uploadRes = await UploadFileAsync(client, project.Id, PointOnlyGeoJson, "points_only.geojson");
        uploadRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var file = (await uploadRes.Content.ReadFromJsonAsync<FileResponse>())!;

        // Attempting direct analysis with point-only file fails
        var analysisRes = await client.PostAsJsonAsync($"/api/projects/{project.Id}/analysis",
            new AnalyzeRequest(file.Id, []));
        analysisRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        var body = await analysisRes.Content.ReadAsStringAsync();
        body.Should().Contain("GEOMETRY_EXTRACTION_FAILED");
    }
    #endregion

    #region IP TC 012 - Inspect Relationships Between File, Project, and Output
    [Fact]
    public async Task IP_TC_012_Process_ValidFile_InspectRelationships_ProjectFileOutputsRemainLinked()
    {
        // IP FR 008, BR 05: Source file, project, and geometry extraction maintain strict linkage
        var (client, _) = await RegisterUserAsync("tc012");
        var project = await CreateProjectWithSiteAsync(client);

        var uploadRes = await UploadFileAsync(client, project.Id, ValidGeoJsonWithPolygons, "linked.geojson");
        var file = (await uploadRes.Content.ReadFromJsonAsync<FileResponse>())!;

        var extractRes = await client.PostAsync($"/api/files/{file.Id}/extract-geometry", null);
        var geo = (await extractRes.Content.ReadFromJsonAsync<GeometryResponse>())!;

        geo.FileId.Should().Be(file.Id);
        file.ProjectId.Should().Be(project.Id);

        // Project details lists the file
        var projectFiles = await client.GetFromJsonAsync<FileResponse[]>($"/api/projects/{project.Id}/files");
        projectFiles.Should().ContainSingle(f => f.Id == file.Id);
    }
    #endregion

    #region IP TC 013 - Reprocess or Replace Input Without Silently Overwriting History
    [Fact]
    public async Task IP_TC_013_ReprocessOrReplace_OriginalSourceAndHistoricalRunsNotSilentlyOverwritten()
    {
        // IP FR 008: Replacement upload creates distinct record; historical analysis run preserves source link
        var (client, _) = await RegisterUserAsync("tc013");
        var project = await CreateProjectWithSiteAsync(client);

        // 1. Upload initial file
        var uploadRes1 = await UploadFileAsync(client, project.Id, ValidGeoJsonWithPolygons, "v1.geojson");
        var file1 = (await uploadRes1.Content.ReadFromJsonAsync<FileResponse>())!;

        // 2. Run analysis with initial file
        var analysisRes = await client.PostAsJsonAsync($"/api/projects/{project.Id}/analysis",
            new AnalyzeRequest(file1.Id, []));
        analysisRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var run = (await analysisRes.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;

        // 3. Upload a distinct replacement file
        const string replacementGeoJson = """
            {
              "type": "FeatureCollection",
              "features": [
                {
                  "type": "Feature",
                  "properties": { "name": "Expanded Zone" },
                  "geometry": {
                    "type": "Polygon",
                    "coordinates": [[[31.40, 30.00], [31.60, 30.00], [31.60, 30.10], [31.40, 30.10], [31.40, 30.00]]]
                  }
                }
              ]
            }
            """;
        var uploadRes2 = await UploadFileAsync(client, project.Id, replacementGeoJson, "v2.geojson");
        uploadRes2.StatusCode.Should().Be(HttpStatusCode.Created);
        var file2 = (await uploadRes2.Content.ReadFromJsonAsync<FileResponse>())!;
        file2.Id.Should().NotBe(file1.Id);

        // 4. Verify historical run still references file1 and original input hash
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var dbRun = await db.AnalysisRuns.SingleAsync(r => r.Id == run.RunId);
        dbRun.EngineeringFileId.Should().Be(file1.Id);
        dbRun.InputSnapshotJson.Should().Contain(file1.HashSha256);
    }
    #endregion

    #region IP TC 014 - Retry Failed Processing Operation
    [Fact]
    public async Task IP_TC_014_Retry_FailedProcessingOperation_NoDuplicateRecordsProduced()
    {
        // IP FR 009: Retrying validate on existing file updates in-place without duplicate records
        var (client, _) = await RegisterUserAsync("tc014");
        var project = await CreateProjectWithSiteAsync(client);

        // 1. Upload invalid file
        var res = await UploadFileAsync(client, project.Id, "{\"type\":\"InvalidRoot\"}", "bad.geojson");
        res.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var count = await db.EngineeringFiles.CountAsync(f => f.ProjectId == project.Id);
            count.Should().Be(1);
        }

        // 2. Fetch the stored invalid file
        var files = await client.GetFromJsonAsync<FileResponse[]>($"/api/projects/{project.Id}/files");
        files.Should().HaveCount(1);
        var badFile = files![0];
        badFile.ValidationStatus.Should().Be("Invalid");

        // 3. Retry validate endpoint
        var retryRes = await client.PostAsync($"/api/files/{badFile.Id}/validate", null);
        retryRes.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Verify still exactly 1 record exists (no duplicate created)
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var count = await db.EngineeringFiles.CountAsync(f => f.ProjectId == project.Id);
            count.Should().Be(1);
        }
    }
    #endregion

    #region IP TC 015 - Attempt Upload to Inaccessible Project
    [Fact]
    public async Task IP_TC_015_AttemptUpload_ToInaccessibleProject_DeniedUnderM1AndM2Rules()
    {
        // BR 06: Cross-organization access denied
        var (alice, _) = await RegisterUserAsync("alice");
        var (bob, _) = await RegisterUserAsync("bob");

        var projectA = await CreateProjectWithSiteAsync(alice, "Alice Project");

        // Bob attempts to upload to Alice's project
        var res = await UploadFileAsync(bob, projectA.Id, ValidGeoJsonWithPolygons);
        res.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Non-existent project
        var nonExistentRes = await UploadFileAsync(alice, Guid.NewGuid(), ValidGeoJsonWithPolygons);
        nonExistentRes.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
    #endregion

    #region IP TC 016 - Complete Processing and Supply Eligible Inputs to Analysis Engine
    [Fact]
    public async Task IP_TC_016_DownstreamAnalysis_OnlySuppliesEligibleProcessedInputs()
    {
        // IP FR 007: Only validated and extractable geometry is supplied to Analysis Engine
        var (client, _) = await RegisterUserAsync("tc016");
        var project = await CreateProjectWithSiteAsync(client);

        var uploadRes = await UploadFileAsync(client, project.Id, ValidGeoJsonWithPolygons);
        uploadRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var file = (await uploadRes.Content.ReadFromJsonAsync<FileResponse>())!;

        // Trigger environmental analysis
        var analysisRes = await client.PostAsJsonAsync($"/api/projects/{project.Id}/analysis",
            new AnalyzeRequest(file.Id, []));
        analysisRes.StatusCode.Should().Be(HttpStatusCode.Created);

        var run = (await analysisRes.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        run.Status.Should().Be(AnalysisStatus.Succeeded.ToString());
        run.Values.Should().NotBeNull();
        run.Values.Should().HaveCount(1);
    }
    #endregion
}
