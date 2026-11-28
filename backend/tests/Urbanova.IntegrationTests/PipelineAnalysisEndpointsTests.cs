using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Api.Analysis;
using Urbanova.Application.AnalysisJobs;
using Urbanova.Application.Auth;
using Urbanova.Application.PipelineIntegration;
using Urbanova.Domain;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Public durable-submission endpoint over HTTP against LocalDB: the full request gate
/// (authentication → X-Project-Id header → bounded body → strict parse → request findings →
/// project existence → ownership → canonicalization/hash → atomic create-or-reuse → 202 with a
/// Location header). Invalid requests never create a job; a valid request persists exactly one
/// queued job with its canonical request and never executes the pipeline. Idempotent replay,
/// terminal non-reuse and queued-result behavior are covered here too. Active-idempotency race
/// protection and unique-conflict recovery are proven at the persistence level in
/// <see cref="AnalysisJobPersistenceTests"/>; this class covers the HTTP submission contract.
/// One registered user per role keeps the auth-register IP budget intact.
/// </summary>
[Collection(IntegrationDbCollection.Name)]
public sealed class PipelineAnalysisEndpointsTests : IntegrationDbTestBase
{
    private const string RunPath = "/api/v1/analysis/run";

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _anon = null!;
    private HttpClient _owner = null!;
    private HttpClient _other = null!;
    private Guid _ownerId;

    public PipelineAnalysisEndpointsTests(IntegrationDbFixture fixture) : base(fixture)
    {
    }

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        _factory = Factory;
        _anon = CreateClient();
        (_owner, _ownerId) = await RegisterUserAsync();
        (_other, _) = await RegisterUserAsync();
    }

    public override async Task DisposeAsync()
    {
        _owner.Dispose();
        _other.Dispose();
        _anon.Dispose();
        await base.DisposeAsync();
    }

    private async Task<(HttpClient Client, Guid UserId)> RegisterUserAsync()
    {
        using var response = await _anon.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest($"pipeline-{Guid.NewGuid():N}@example.com", "Str0ng!Pass1", null));
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var auth = (await response.Content.ReadFromJsonAsync<AuthResponse>())!;

        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return (client, auth.UserId);
    }

    private async Task<Guid> SeedProjectAsync(Guid ownerId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var project = new Project
        {
            OwnerId = ownerId,
            Name = "Pipeline request project",
            Status = ProjectStatus.Draft,
        };
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        return project.Id;
    }

    private async Task AssertNoJobRowsAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.AnalysisJobs.CountAsync()).Should().Be(0, "a rejected request must never create a job");
        (await db.AnalysisJobResults.CountAsync()).Should().Be(0, "a rejected request must never store a result");
        (await db.AnalysisRuns.CountAsync()).Should().Be(0, "the legacy HeatV01 graph must stay untouched");
    }

    private static StringContent Json(string payload) => new(payload, Encoding.UTF8, "application/json");

    private static HttpRequestMessage Post(string? projectIdHeader, HttpContent? body, params string[] extraHeaderValues)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, RunPath) { Content = body ?? Json("{}") };

        if (projectIdHeader is not null)
        {
            request.Headers.TryAddWithoutValidation(ProjectIdHeader.HeaderName, projectIdHeader);
        }

        foreach (var value in extraHeaderValues)
        {
            request.Headers.TryAddWithoutValidation(ProjectIdHeader.HeaderName, value);
        }

        return request;
    }

    private static async Task<JsonElement> ReadProblemAsync(HttpResponseMessage response)
    {
        response.Content.Headers.ContentType?.MediaType.Should().Be(AnalysisProblemDetails.ContentType,
            "every controlled run failure is served as application/problem+json");

        var body = await response.Content.ReadAsStringAsync();
        body.Should().NotBeNullOrWhiteSpace("every analysis failure is a ProblemDetails payload");
        using var document = JsonDocument.Parse(body);
        return document.RootElement.Clone();
    }

    private static void AssertProblem(JsonElement problem, int status, string code, string? expectedTitle = null)
    {
        problem.GetProperty("status").GetInt32().Should().Be(status);
        problem.GetProperty("code").GetString().Should().Be(code);

        var title = problem.GetProperty("title").GetString();
        title.Should().NotBeNullOrWhiteSpace();
        title.Should().NotBe(code, "the stable machine code travels in the code extension, never in the title");

        if (expectedTitle is not null)
        {
            title.Should().Be(expectedTitle);
        }

        problem.GetProperty("type").GetString().Should().Be($"https://urbanova.local/errors/{code.ToLowerInvariant()}");
        problem.GetProperty("instance").GetString().Should().Be(RunPath);
        problem.GetProperty("traceId").GetString().Should().NotBeNullOrWhiteSpace();
    }

    private static void AssertFirstFinding(JsonElement problem, string expectedCode)
    {
        problem.GetProperty("errors").EnumerateArray().Should().NotBeEmpty();
        var first = problem.GetProperty("errors")[0];
        first.GetProperty("code").GetString().Should().Be(expectedCode);
        first.GetProperty("path").GetString().Should().NotBeNullOrWhiteSpace();
        first.GetProperty("message").GetString().Should().NotBeNullOrWhiteSpace();
        first.EnumerateObject().Select(property => property.Name)
            .Should().BeEquivalentTo(["code", "path", "message"], "findings never carry raw payload values");
    }

    // ----- authentication / header gate -----

    [Fact]
    public async Task Run_WithoutToken_Returns401_BeforeAnyHeaderOrBodyHandling()
    {
        using var response = await _anon.SendAsync(Post(Guid.NewGuid().ToString(), Json("{}")));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // The framework JWT challenge is bodyless: OpenAPI must not (and does not) document a
        // controlled ProblemDetails body for 401.
        response.Content.Headers.ContentType.Should().BeNull();
        (await response.Content.ReadAsStringAsync()).Should().BeEmpty();
        await AssertNoJobRowsAsync();
    }

    [Fact]
    public async Task Run_MissingHeader_Returns400ProjectIdRequired()
    {
        using var response = await _owner.SendAsync(Post(projectIdHeader: null, Json("{}")));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        AssertProblem(await ReadProblemAsync(response), 400, ProjectIdHeader.RequiredCode, "Project header required");
        await AssertNoJobRowsAsync();
    }

    [Theory]
    // An empty value cannot be delivered through HttpRequestMessage (the client drops it before
    // the server sees it); the parser-level empty case is covered by ProjectIdHeaderTests.
    [InlineData("   ")]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task Run_InvalidHeader_Returns400ProjectIdInvalid(string headerValue)
    {
        using var response = await _owner.SendAsync(Post(headerValue, Json("{}")));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        AssertProblem(await ReadProblemAsync(response), 400, ProjectIdHeader.InvalidCode, "Invalid project header");
        await AssertNoJobRowsAsync();
    }

    [Fact]
    public async Task Run_MultipleHeaderValues_Returns400ProjectIdInvalid()
    {
        using var response = await _owner.SendAsync(
            Post(Guid.NewGuid().ToString(), Json("{}"), extraHeaderValues: Guid.NewGuid().ToString()));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        AssertProblem(await ReadProblemAsync(response), 400, ProjectIdHeader.InvalidCode, "Invalid project header");
        await AssertNoJobRowsAsync();
    }

    // ----- body gate: structural 400s, contract 422, size 413 -----

    [Fact]
    public async Task Run_MalformedJson_Returns400JsonInvalid()
    {
        using var response = await _owner.SendAsync(Post(Guid.NewGuid().ToString(), Json("{ \"site_geojson\": ")));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await ReadProblemAsync(response);
        AssertProblem(problem, 400, PipelineRequestValidationCodes.JsonInvalid, "Invalid analysis request JSON");
        AssertFirstFinding(problem, PipelineRequestValidationCodes.JsonInvalid);
        await AssertNoJobRowsAsync();
    }

    [Fact]
    public async Task Run_UnknownRootMember_Returns400UnknownField()
    {
        using var response = await _owner.SendAsync(Post(
            Guid.NewGuid().ToString(),
            Json("{ \"site_geojson\": null, \"project_id\": \"1\" }")));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        AssertProblem(await ReadProblemAsync(response), 400, PipelineRequestValidationCodes.UnknownField);
        await AssertNoJobRowsAsync();
    }

    [Fact]
    public async Task Run_DuplicateMember_Returns400DuplicateField()
    {
        using var response = await _owner.SendAsync(Post(
            Guid.NewGuid().ToString(),
            Json("{ \"site_geojson\": null, \"analysis_month\": 10, \"analysis_month\": 11 }")));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        AssertProblem(await ReadProblemAsync(response), 400, PipelineRequestValidationCodes.DuplicateField);
        await AssertNoJobRowsAsync();
    }

    [Fact]
    public async Task Run_WrongMemberType_Returns400FieldTypeInvalid()
    {
        const string payload = """
        {
          "site_geojson": {
            "type": "Feature",
            "properties": {
              "site_id": "SITE-EG-2024-001",
              "site_name": "New Cairo District 5",
              "governorate": "Cairo",
              "district": "New Cairo"
            },
            "geometry": {
              "type": "Polygon",
              "coordinates": [[[31.45, 30.02], [31.50, 30.02], [31.50, 30.06], [31.45, 30.06], [31.45, 30.02]]]
            }
          },
          "grid_resolution_m": "30"
        }
        """;

        using var response = await _owner.SendAsync(Post(Guid.NewGuid().ToString(), Json(payload)));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        AssertProblem(await ReadProblemAsync(response), 400, PipelineRequestValidationCodes.FieldTypeInvalid);
        await AssertNoJobRowsAsync();
    }

    [Fact]
    public async Task Run_MissingRequiredMember_Returns422SiteGeoJsonRequired()
    {
        using var response = await _owner.SendAsync(Post(Guid.NewGuid().ToString(), Json("{}")));

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var problem = await ReadProblemAsync(response);
        AssertProblem(problem, 422, PipelineRequestValidationCodes.SiteGeoJsonRequired);
        AssertFirstFinding(problem, PipelineRequestValidationCodes.SiteGeoJsonRequired);
        await AssertNoJobRowsAsync();
    }

    // ----- scientific contract violations: 422 (never silent acceptance) -----

    [Fact]
    public async Task Run_UnsupportedPointGeometry_Returns422UnsupportedGeometryType()
    {
        const string payload = """
        {
          "site_geojson": {
            "type": "Feature",
            "properties": {
              "site_id": "SITE-EG-2024-001",
              "site_name": "New Cairo District 5",
              "governorate": "Cairo",
              "district": "New Cairo"
            },
            "geometry": { "type": "Point", "coordinates": [31.45, 30.02] }
          }
        }
        """;

        using var response = await _owner.SendAsync(Post(Guid.NewGuid().ToString(), Json(payload)));

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var problem = await ReadProblemAsync(response);
        AssertProblem(problem, 422, PipelineRequestValidationCodes.UnsupportedGeometryType,
            "Invalid analysis request");
        AssertFirstFinding(problem, PipelineRequestValidationCodes.UnsupportedGeometryType);
        await AssertNoJobRowsAsync();
    }

    [Fact]
    public async Task Run_ExplicitCrsMember_Returns422UnsupportedCrs()
    {
        const string payload = """
        {
          "site_geojson": {
            "type": "Feature",
            "properties": {
              "site_id": "SITE-EG-2024-001",
              "site_name": "New Cairo District 5",
              "governorate": "Cairo",
              "district": "New Cairo"
            },
            "geometry": {
              "type": "Polygon",
              "coordinates": [[[31.45, 30.02], [31.50, 30.02], [31.50, 30.06], [31.45, 30.06], [31.45, 30.02]]]
            },
            "crs": { "type": "name", "properties": { "name": "urn:ogc:def:crs:OGC:1.3:CRS84" } }
          }
        }
        """;

        using var response = await _owner.SendAsync(Post(Guid.NewGuid().ToString(), Json(payload)));

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var problem = await ReadProblemAsync(response);
        AssertProblem(problem, 422, PipelineRequestValidationCodes.UnsupportedCrs, "Invalid analysis request");
        AssertFirstFinding(problem, PipelineRequestValidationCodes.UnsupportedCrs);
        await AssertNoJobRowsAsync();
    }

    [Fact]
    public async Task Run_MultiFeatureFeatureCollection_Returns422MultipleUnsupported()
    {
        const string feature = """
        {
          "type": "Feature",
          "properties": {
            "site_id": "SITE-EG-2024-001",
            "site_name": "New Cairo District 5",
            "governorate": "Cairo",
            "district": "New Cairo"
          },
          "geometry": {
            "type": "Polygon",
            "coordinates": [[[31.45, 30.02], [31.50, 30.02], [31.50, 30.06], [31.45, 30.06], [31.45, 30.02]]]
          }
        }
        """;
        var payload = $"{{ \"site_geojson\": {{ \"type\": \"FeatureCollection\", \"features\": [{feature}, {feature}] }} }}";

        using var response = await _owner.SendAsync(Post(Guid.NewGuid().ToString(), Json(payload)));

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var problem = await ReadProblemAsync(response);
        AssertProblem(problem, 422, PipelineRequestValidationCodes.FeatureCollectionMultipleUnsupported,
            "Invalid analysis request");
        AssertFirstFinding(problem, PipelineRequestValidationCodes.FeatureCollectionMultipleUnsupported);
        await AssertNoJobRowsAsync();
    }

    [Fact]
    public async Task Run_NonNullConfidenceOverride_Returns422ConfidenceOverrideForbidden()
    {
        // The reserved data_confidence_override field accepts only null/missing in this phase.
        var payload = ValidRequest().Replace(
            "\"site_geojson\"",
            "\"data_confidence_override\": \"HIGH\",\n  \"site_geojson\"",
            StringComparison.Ordinal);

        using var response = await _owner.SendAsync(Post(Guid.NewGuid().ToString(), Json(payload)));

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var problem = await ReadProblemAsync(response);
        AssertProblem(problem, 422, PipelineRequestValidationCodes.ConfidenceOverrideForbidden,
            "Invalid analysis request");
        AssertFirstFinding(problem, PipelineRequestValidationCodes.ConfidenceOverrideForbidden);
        await AssertNoJobRowsAsync();
    }

    [Fact]
    public async Task Run_TooComplexPayload_Returns422TooComplex()
    {
        const int depth = 70;
        var payload = "{ \"site_geojson\": "
            + new string('[', depth) + new string(']', depth) + " }";

        using var response = await _owner.SendAsync(Post(Guid.NewGuid().ToString(), Json(payload)));

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        AssertProblem(await ReadProblemAsync(response), 422, PipelineRequestValidationCodes.TooComplex,
            "Analysis request too complex");
        await AssertNoJobRowsAsync();
    }

    [Fact]
    public async Task Run_BodyAboveTheLimit_Returns413_WithoutParsingOrCreatingAnything()
    {
        // Above the 4 MiB operational limit and structurally invalid JSON: the size gate must win.
        var oversized = new byte[PipelineRequestLimits.MaxRequestBodyBytes + 1];
        Array.Fill(oversized, (byte)'{');
        var content = new ByteArrayContent(oversized);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        using var response = await _owner.SendAsync(Post(Guid.NewGuid().ToString(), content));

        response.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        var problem = await ReadProblemAsync(response);
        AssertProblem(problem, 413, PipelineRequestValidationCodes.TooLarge, "Request too large");
        AssertFirstFinding(problem, PipelineRequestValidationCodes.TooLarge);
        await AssertNoJobRowsAsync();
    }

    [Fact]
    public async Task Run_UnknownLengthBodyAboveTheLimit_Returns413TooLarge()
    {
        // No declared Content-Length (chunked-style delivery): the bounded reader must detect the
        // body one byte past the limit itself, not via the declared-length fast path. The test
        // host may normalize an unknown length into a declared one; the directly asserted contract
        // is the same either way (413 PIPELINE_REQUEST_TOO_LARGE, zero jobs) and the reader's
        // unknown-length path has dedicated unit coverage in AnalysisRequestBodyReaderTests.
        var content = new UnknownLengthContent(PipelineRequestLimits.MaxRequestBodyBytes + 1);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        using var response = await _owner.SendAsync(Post(Guid.NewGuid().ToString(), content));

        response.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        var problem = await ReadProblemAsync(response);
        AssertProblem(problem, 413, PipelineRequestValidationCodes.TooLarge, "Request too large");
        AssertFirstFinding(problem, PipelineRequestValidationCodes.TooLarge);
        await AssertNoJobRowsAsync();
    }

    // ----- project gate: 404 / 403 -----

    [Fact]
    public async Task Run_UnknownProject_Returns404ProjectNotFound()
    {
        var unknownProjectId = Guid.NewGuid();

        using var response = await _owner.SendAsync(Post(unknownProjectId.ToString(), Json(ValidRequest())));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var problem = await ReadProblemAsync(response);
        AssertProblem(problem, 404, "PROJECT_NOT_FOUND", "Project not found");
        problem.GetProperty("detail").GetString().Should().Be("The project was not found.")
            .And.NotContain(unknownProjectId.ToString(), "public not-found details never echo identifiers");
        await AssertNoJobRowsAsync();
    }

    [Fact]
    public async Task Run_OtherUsersProject_Returns403ProjectForbidden()
    {
        var projectId = await SeedProjectAsync(_ownerId);

        using var response = await _other.SendAsync(Post(projectId.ToString(), Json(ValidRequest())));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var problem = await ReadProblemAsync(response);
        AssertProblem(problem, 403, "PROJECT_FORBIDDEN", "Forbidden");
        await AssertNoJobRowsAsync();
    }

    // ----- durable acceptance, idempotency and read-side behavior -----

    [Fact]
    public async Task Run_ValidOwnedRequest_Returns202PersistsOneQueuedJobAndServesIt()
    {
        var projectId = await SeedProjectAsync(_ownerId);

        using var response = await _owner.SendAsync(Post(projectId.ToString(), Json(ValidRequest())));

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");

        var body = await ReadJsonAsync(response);
        body.EnumerateObject().Select(property => property.Name)
            .Should().BeEquivalentTo(["job_id", "status", "status_url", "result_url"],
                "the accepted body is exactly the four public fields");
        body.EnumerateObject().Should().HaveCount(4);

        var jobId = body.GetProperty("job_id").GetGuid();
        jobId.Should().NotBe(Guid.Empty);
        body.GetProperty("status").GetString().Should().Be("queued");
        body.GetProperty("status_url").GetString().Should().Be($"/api/v1/analysis/status/{jobId}");
        body.GetProperty("result_url").GetString().Should().Be($"/api/v1/analysis/result/{jobId}");
        response.Headers.Location!.ToString().Should().Be($"/api/v1/analysis/status/{jobId}");

        var serializedBody = await response.Content.ReadAsStringAsync();
        serializedBody.Should().NotContain("request_json").And.NotContain("request_hash")
            .And.NotContain("row_version").And.NotContain("created_at")
            .And.NotContain("project_id").And.NotContain("PipelineMode");

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.AnalysisJobs.CountAsync()).Should().Be(1);
            (await db.AnalysisJobResults.CountAsync()).Should().Be(0, "submission never creates a result");
            (await db.AnalysisRuns.CountAsync()).Should().Be(0, "the legacy HeatV01 graph stays untouched");

            var job = await db.AnalysisJobs.SingleAsync();
            job.Id.Should().Be(jobId);
            job.ProjectId.Should().Be(projectId);
            job.RequestedByUserId.Should().Be(_ownerId);
            job.Status.Should().Be(AnalysisStatus.Queued);
            job.PipelineMode.Should().Be(AnalysisPipelineMode.Proxy);
            job.ClipToBoundary.Should().BeFalse();
            job.RequestHash.Should().MatchRegex("^[0-9a-f]{64}$");
            job.ActiveIdempotencyKey.Should().Be(
                AnalysisJob.ComputeActiveIdempotencyKey(_ownerId, projectId, job.RequestHash));

            using var request = JsonDocument.Parse(job.RequestJson);
            request.RootElement.EnumerateObject().Select(property => property.Name)
                .Should().Equal(
                    ["analysis_month", "analysis_year", "boundary_geojson", "config", "description", "project_name"],
                    "the persisted payload is the canonical Python AnalysisRequestSchema, key-sorted");
            request.RootElement.GetProperty("analysis_year").GetInt32().Should().Be(2025);
            request.RootElement.GetProperty("analysis_month").GetInt32().Should().Be(6);
            request.RootElement.TryGetProperty("project_id", out _).Should().BeFalse(
                "project context lives in its own column, never in the canonical Python body");
            request.RootElement.TryGetProperty("clip_to_boundary", out _).Should().BeFalse(
                "clip is persisted separately and has no Python wire member");
        }

        // The status projection reflects the queued job, and the result route is not ready.
        using var status = await _owner.GetAsync($"/api/v1/analysis/status/{jobId}");
        status.StatusCode.Should().Be(HttpStatusCode.OK);
        var statusBody = await ReadJsonAsync(status);
        statusBody.GetProperty("status").GetString().Should().Be("queued");
        statusBody.GetProperty("has_result").GetBoolean().Should().BeFalse();

        using var result = await _owner.GetAsync($"/api/v1/analysis/result/{jobId}");
        result.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ReadProblemAsync(result)).GetProperty("code").GetString()
            .Should().Be(AnalysisJobErrorCodes.NotReady);

        (await CountJobsAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Run_IdenticalActiveRequest_Returns202WithTheSameJob()
    {
        var projectId = await SeedProjectAsync(_ownerId);

        using var first = await _owner.SendAsync(Post(projectId.ToString(), Json(ValidRequest())));
        using var second = await _owner.SendAsync(Post(projectId.ToString(), Json(ValidRequest())));

        first.StatusCode.Should().Be(HttpStatusCode.Accepted);
        second.StatusCode.Should().Be(HttpStatusCode.Accepted);

        var firstBody = await ReadJsonAsync(first);
        var secondBody = await ReadJsonAsync(second);
        var jobId = firstBody.GetProperty("job_id").GetGuid();

        secondBody.GetProperty("job_id").GetGuid().Should().Be(jobId,
            "an identical request from the same user and project reuses the active job");
        secondBody.GetProperty("status").GetString().Should().Be("queued");
        second.Headers.Location!.ToString().Should().Be($"/api/v1/analysis/status/{jobId}");
        (await CountJobsAsync()).Should().Be(1, "idempotent replay never creates a second row");
    }

    [Fact]
    public async Task Run_IdenticalRequestWhileRunning_Returns202WithTheSameRunningJob()
    {
        var projectId = await SeedProjectAsync(_ownerId);

        Guid firstJobId;
        using (var first = await _owner.SendAsync(Post(projectId.ToString(), Json(ValidRequest()))))
        {
            first.StatusCode.Should().Be(HttpStatusCode.Accepted);
            firstJobId = (await ReadJsonAsync(first)).GetProperty("job_id").GetGuid();
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var job = await db.AnalysisJobs.SingleAsync(candidate => candidate.Id == firstJobId);
            job.MarkRunning();
            await db.SaveChangesAsync();
        }

        using var replay = await _owner.SendAsync(Post(projectId.ToString(), Json(ValidRequest())));

        replay.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var replayBody = await ReadJsonAsync(replay);
        replayBody.GetProperty("job_id").GetGuid().Should().Be(firstJobId,
            "the idempotency slot stays held while a job is running");
        replayBody.GetProperty("status").GetString().Should().Be("running");
        replay.Headers.Location!.ToString().Should().Be($"/api/v1/analysis/status/{firstJobId}");
        (await CountJobsAsync()).Should().Be(1, "a running replay never creates a second row");

        using var status = await _owner.GetAsync($"/api/v1/analysis/status/{firstJobId}");
        status.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadJsonAsync(status)).GetProperty("status").GetString().Should().Be("running");
    }

    [Fact]
    public async Task Run_AfterTerminalTransition_DoesNotReuseTheFinishedJob()
    {
        var projectId = await SeedProjectAsync(_ownerId);

        Guid firstJobId;
        using (var first = await _owner.SendAsync(Post(projectId.ToString(), Json(ValidRequest()))))
        {
            first.StatusCode.Should().Be(HttpStatusCode.Accepted);
            firstJobId = (await ReadJsonAsync(first)).GetProperty("job_id").GetGuid();
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var job = await db.AnalysisJobs.SingleAsync(candidate => candidate.Id == firstJobId);
            job.MarkSucceeded();
            await db.SaveChangesAsync();
        }

        using var second = await _owner.SendAsync(Post(projectId.ToString(), Json(ValidRequest())));

        second.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var secondJobId = (await ReadJsonAsync(second)).GetProperty("job_id").GetGuid();
        secondJobId.Should().NotBe(firstJobId, "terminal jobs are never reused for idempotency");
        (await CountJobsAsync()).Should().Be(2);
    }

    [Fact]
    public async Task Run_DuplicateJsonMembers_AreStillRejectedBeforeAnyPersistence()
    {
        var projectId = await SeedProjectAsync(_ownerId);
        var payload = ValidRequest().Replace(
            "\"analysis_year\": 2025,",
            "\"analysis_year\": 2025, \"analysis_year\": 2025,",
            StringComparison.Ordinal);

        using var response = await _owner.SendAsync(Post(projectId.ToString(), Json(payload)));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        AssertProblem(await ReadProblemAsync(response), 400, PipelineRequestValidationCodes.DuplicateField);
        await AssertNoJobRowsAsync();
    }

    private async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private async Task<int> CountJobsAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.AnalysisJobs.CountAsync();
    }

    private static string ValidRequest() => """
    {
      "analysis_year": 2025,
      "analysis_month": 6,
      "site_geojson": {
        "type": "Feature",
        "properties": {
          "site_id": "SITE-EG-2024-001",
          "site_name": "New Cairo District 5",
          "governorate": "Cairo",
          "district": "New Cairo"
        },
        "geometry": {
          "type": "Polygon",
          "coordinates": [
            [
              [31.45, 30.02],
              [31.50, 30.02],
              [31.50, 30.06],
              [31.45, 30.06],
              [31.45, 30.02]
            ]
          ]
        }
      }
    }
    """;

    /// <summary>
    /// Request content with no declared length (chunked-style transfer): the server sees a null
    /// Content-Length, so the bounded reader must enforce the limit while reading.
    /// </summary>
    private sealed class UnknownLengthContent(int byteCount) : HttpContent
    {
        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeAsync(stream);

        protected override Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context,
            CancellationToken cancellationToken) =>
            SerializeAsync(stream, cancellationToken);

        private async Task SerializeAsync(Stream stream, CancellationToken cancellationToken = default)
        {
            var chunk = new byte[64 * 1024];
            Array.Fill(chunk, (byte)'{');

            var remaining = byteCount;
            while (remaining > 0)
            {
                var size = Math.Min(chunk.Length, remaining);
                await stream.WriteAsync(chunk.AsMemory(0, size), cancellationToken);
                remaining -= size;
            }
        }
    }
}
