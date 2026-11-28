using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Urbanova.Api.Analysis;
using Urbanova.Application.AnalysisJobs;
using Urbanova.Application.Auth;
using Urbanova.Domain;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.AnalysisJobs;
using Urbanova.Infrastructure.Persistence;
using Urbanova.Infrastructure.Pipeline;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Read-side status/result endpoints over HTTP against LocalDB with seeded jobs and stored
/// payloads: the ownership/lifecycle/result-presence gates, the status projection (seven
/// snake_case fields, no payload), the full stored-result verification gate (integrity, strict
/// parse, schema version, contract validation) and the successful serving of a fully validated
/// pipeline response as the response root.
/// </summary>
public sealed class PipelineAnalysisReadEndpointsTests : IAsyncLifetime
{
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _anon = null!;
    private HttpClient _owner = null!;
    private HttpClient _other = null!;
    private Guid _ownerId;
    private Guid _otherId;
    private QueryServiceCallCounter _queryCalls = null!;

    public async Task InitializeAsync()
    {
        _factory = await ExclusiveTestDatabase.ResetAndCreateFactoryAsync(
            configureTestServices: services =>
        {
            // Test-only counting decorator: proves that framework 404s (malformed job ids) and
            // 401s never reach the read surface. Every other test keeps exercising the real EF
            // service through the delegating wrapper.
            services.RemoveAll<IAnalysisJobQueryService>();
            services.AddSingleton<QueryServiceCallCounter>();
            services.AddScoped<IAnalysisJobQueryService>(provider => new CountingAnalysisJobQueryService(
                ActivatorUtilities.CreateInstance<AnalysisJobQueryService>(provider),
                provider.GetRequiredService<QueryServiceCallCounter>()));
        });

        _queryCalls = _factory.Services.GetRequiredService<QueryServiceCallCounter>();

        _anon = _factory.CreateClient();
        (_owner, _ownerId) = await RegisterUserAsync();
        (_other, _otherId) = await RegisterUserAsync();
    }

    public async Task DisposeAsync()
    {
        _owner.Dispose();
        _other.Dispose();
        _anon.Dispose();
        await _factory.DisposeAsync();
    }

    private async Task<(HttpClient Client, Guid UserId)> RegisterUserAsync()
    {
        using var response = await _anon.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest($"read-{Guid.NewGuid():N}@example.com", "Str0ng!Pass1", null));
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var auth = (await response.Content.ReadFromJsonAsync<AuthResponse>())!;

        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return (client, auth.UserId);
    }

    private async Task<Guid> SeedJobAsync(
        Guid ownerId,
        AnalysisStatus status,
        string? payloadJson = null,
        string? payloadHash = null,
        long? sizeBytes = null,
        string? persistedHashOverride = null)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var project = new Project
        {
            OwnerId = ownerId,
            Name = "Stored analysis project",
            Status = ProjectStatus.Draft,
        };
        db.Projects.Add(project);
        await db.SaveChangesAsync();

        var job = AnalysisJob.Create(
            project.Id,
            ownerId,
            """{"analysis_year":2026}""",
            new string('a', 64),
            AnalysisPipelineMode.Proxy,
            false);
        db.AnalysisJobs.Add(job);
        await db.SaveChangesAsync();

        if (job.Status != status)
        {
            // The lifecycle is normally advanced by the (not yet existing) worker; the test seeds
            // the persisted state directly through the change tracker. Terminal rows release the
            // idempotency slot exactly as the domain transition would.
            db.Entry(job).Property(candidate => candidate.Status).CurrentValue = status;

            if (status is AnalysisStatus.Succeeded or AnalysisStatus.Failed)
            {
                db.Entry(job).Property(candidate => candidate.ActiveIdempotencyKey).CurrentValue = null;
            }

            await db.SaveChangesAsync();
        }

        if (payloadJson is not null)
        {
            var hash = payloadHash ?? HashOf(payloadJson);
            var size = sizeBytes ?? Encoding.UTF8.GetByteCount(payloadJson);
            var stored = AnalysisJobResult.Create(job.Id, payloadJson, hash, size);
            db.AnalysisJobResults.Add(stored);
            await db.SaveChangesAsync();

            if (persistedHashOverride is not null)
            {
                // The Domain factory enforces the 64-hex shape; the persistence-boundary verifier
                // must still reject a stored value that violates it, so the test writes it through
                // the change tracker.
                db.Entry(stored).Property(candidate => candidate.PayloadHash).CurrentValue = persistedHashOverride;
                await db.SaveChangesAsync();
            }
        }

        return job.Id;
    }

    private async Task<Guid> SeedUnknownStatusJobAsync(Guid ownerId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var project = new Project
        {
            OwnerId = ownerId,
            Name = "Corrupt status project",
            Status = ProjectStatus.Draft,
        };
        db.Projects.Add(project);
        await db.SaveChangesAsync();

        var job = AnalysisJob.Create(
            project.Id,
            ownerId,
            """{"analysis_year":2026}""",
            new string('a', 64),
            AnalysisPipelineMode.Proxy,
            false);
        db.AnalysisJobs.Add(job);
        await db.SaveChangesAsync();
        db.Entry(job).Property(candidate => candidate.Status).CurrentValue = (AnalysisStatus)99;
        await db.SaveChangesAsync();
        return job.Id;
    }

    private static string HashOf(string payloadJson) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payloadJson)));

    private static string FixtureJson(string fileName) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Pipeline", fileName));

    private static async Task<JsonElement> ReadProblemAsync(HttpResponseMessage response)
    {
        response.Content.Headers.ContentType?.MediaType.Should().Be(AnalysisProblemDetails.ContentType,
            "every controlled analysis failure is served as application/problem+json");

        var body = await response.Content.ReadAsStringAsync();
        body.Should().NotBeNullOrWhiteSpace("every analysis failure is a ProblemDetails payload");
        using var document = JsonDocument.Parse(body);
        return document.RootElement.Clone();
    }

    /// <summary>
    /// Controlled result failures must never echo stored payload content, stored hashes, geometry,
    /// computed/expected integrity values or stack frames.
    /// </summary>
    private static async Task AssertNoStoredValueLeakAsync(HttpResponseMessage response, params string[] storedValues)
    {
        var body = await response.Content.ReadAsStringAsync();

        body.Should().NotContain("SITE-SYNTH-001", "stored payload content is never echoed");
        body.Should().NotContain("site_profile", "stored payload section names are never echoed");
        body.Should().NotContain("geometry", "no stored geometry is echoed");
        body.Should().NotContain("payloadHash");
        body.Should().NotContain("SHA256");
        body.Should().NotContain("   at ", "no stack frame is exposed");
        body.Should().NotMatchRegex("[0-9a-fA-F]{64}", "no stored or computed hash value is echoed");

        foreach (var storedValue in storedValues)
        {
            body.Should().NotContain(storedValue);
        }
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    // ----- status projection -----

    [Theory]
    [InlineData(AnalysisStatus.Queued, "queued")]
    [InlineData(AnalysisStatus.Running, "running")]
    [InlineData(AnalysisStatus.Succeeded, "succeeded")]
    [InlineData(AnalysisStatus.Failed, "failed")]
    public async Task Status_ProjectsTheSevenFieldContract(AnalysisStatus status, string expected)
    {
        var jobId = await SeedJobAsync(_ownerId, status);

        using var response = await _owner.GetAsync($"/api/v1/analysis/status/{jobId}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        var statusBody = await ReadJsonAsync(response);
        statusBody.EnumerateObject().Select(property => property.Name)
            .Should().BeEquivalentTo(
                ["job_id", "project_id", "status", "created_at", "updated_at", "has_result", "row_version"],
                "the projection is exactly the documented seven snake_case fields");
        statusBody.EnumerateObject().Should().HaveCount(7);
        statusBody.GetProperty("job_id").GetGuid().Should().Be(jobId);
        statusBody.GetProperty("status").GetString().Should().Be(expected);
        statusBody.GetProperty("has_result").GetBoolean().Should().BeFalse();
        statusBody.GetProperty("row_version").GetString().Should().NotBeNullOrWhiteSpace();
        statusBody.GetProperty("created_at").GetString().Should().NotBeNullOrWhiteSpace();
        statusBody.GetProperty("updated_at").GetString().Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Status_SucceededWithStoredResult_ReportsHasResult_WithoutLoadingThePayload()
    {
        var jobId = await SeedJobAsync(_ownerId, AnalysisStatus.Succeeded, FixtureJson("pipeline-response.synthetic.valid-high.json"));

        using var response = await _owner.GetAsync($"/api/v1/analysis/status/{jobId}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(body);
        document.RootElement.GetProperty("has_result").GetBoolean().Should().BeTrue();

        // Presence only: no payload content ever appears in the status projection.
        body.Should().NotContain("SITE-SYNTH-001");
        body.Should().NotContain("site_profile");
        body.Should().NotContain("sections");
    }

    [Fact]
    public async Task Status_Anonymous_Returns401()
    {
        using var response = await _anon.GetAsync($"/api/v1/analysis/status/{Guid.NewGuid()}");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Status_MissingJob_Returns404AnalysisJobNotFound()
    {
        var missingJobId = Guid.NewGuid();

        using var response = await _owner.GetAsync($"/api/v1/analysis/status/{missingJobId}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var problem = await ReadProblemAsync(response);
        problem.GetProperty("code").GetString().Should().Be(AnalysisJobErrorCodes.JobNotFound);
        problem.GetProperty("title").GetString().Should().Be("Analysis job not found");
        problem.GetProperty("detail").GetString().Should().Be("The analysis job was not found.")
            .And.NotContain(missingJobId.ToString(), "public not-found details never echo identifiers");
    }

    [Fact]
    public async Task Result_MalformedJobId_ReturnsFramework404_WithoutReachingTheQueryService()
    {
        var before = _queryCalls.Count;

        using var response = await _owner.GetAsync("/api/v1/analysis/result/not-a-guid");

        // The {job_id:guid} route constraint fails before any endpoint executes: framework 404,
        // bodyless, no controlled problem and no query-service call.
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType.Should().BeNull();
        (await response.Content.ReadAsStringAsync()).Should().BeEmpty();
        _queryCalls.Count.Should().Be(before, "route mismatches never reach the read surface");
    }

    [Fact]
    public async Task Status_MalformedJobId_ReturnsFramework404_WithoutReachingTheQueryService()
    {
        var before = _queryCalls.Count;

        using var response = await _owner.GetAsync("/api/v1/analysis/status/not-a-guid");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType.Should().BeNull();
        (await response.Content.ReadAsStringAsync()).Should().BeEmpty();
        _queryCalls.Count.Should().Be(before, "route mismatches never reach the read surface");
    }

    [Fact]
    public async Task Status_OtherUsersJob_Returns403AnalysisJobForbidden()
    {
        var jobId = await SeedJobAsync(_otherId, AnalysisStatus.Queued);

        using var response = await _owner.GetAsync($"/api/v1/analysis/status/{jobId}");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var problem = await ReadProblemAsync(response);
        problem.GetProperty("code").GetString().Should().Be(AnalysisJobErrorCodes.JobForbidden);
        problem.GetProperty("title").GetString().Should().Be("Forbidden");
    }

    [Fact]
    public async Task Status_UnknownPersistedStatus_Returns500WithoutLeakingTheRawValue()
    {
        var jobId = await SeedUnknownStatusJobAsync(_ownerId);

        using var response = await _owner.GetAsync($"/api/v1/analysis/status/{jobId}");

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var problem = await ReadProblemAsync(response);
        problem.GetProperty("code").GetString().Should().Be(AnalysisJobErrorCodes.InternalError);
        problem.GetProperty("detail").GetString().Should().Be("An unexpected error occurred.",
            "an unknown persisted status value is an internal failure with a generic detail");
    }

    // ----- result gate -----

    [Fact]
    public async Task Result_Anonymous_Returns401()
    {
        using var response = await _anon.GetAsync($"/api/v1/analysis/result/{Guid.NewGuid()}");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Result_MissingJob_Returns404AnalysisJobNotFound()
    {
        var missingJobId = Guid.NewGuid();

        using var response = await _owner.GetAsync($"/api/v1/analysis/result/{missingJobId}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var problem = await ReadProblemAsync(response);
        problem.GetProperty("code").GetString().Should().Be(AnalysisJobErrorCodes.JobNotFound);
        problem.GetProperty("title").GetString().Should().Be("Analysis job not found");
        problem.GetProperty("detail").GetString().Should().Be("The analysis job was not found.")
            .And.NotContain(missingJobId.ToString(), "public not-found details never echo identifiers");
    }

    [Fact]
    public async Task Result_OtherUsersJob_Returns403AnalysisJobForbidden()
    {
        var jobId = await SeedJobAsync(_otherId, AnalysisStatus.Succeeded, FixtureJson("pipeline-response.synthetic.valid-high.json"));

        using var response = await _owner.GetAsync($"/api/v1/analysis/result/{jobId}");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var problem = await ReadProblemAsync(response);
        problem.GetProperty("code").GetString().Should().Be(AnalysisJobErrorCodes.JobForbidden);
        problem.GetProperty("title").GetString().Should().Be("Forbidden");
    }

    [Theory]
    [InlineData(AnalysisStatus.Queued)]
    [InlineData(AnalysisStatus.Running)]
    public async Task Result_NotFinishedJob_Returns409AnalysisNotReady(AnalysisStatus status)
    {
        var jobId = await SeedJobAsync(_ownerId, status);

        using var response = await _owner.GetAsync($"/api/v1/analysis/result/{jobId}");

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var problem = await ReadProblemAsync(response);
        problem.GetProperty("code").GetString().Should().Be(AnalysisJobErrorCodes.NotReady);
        problem.GetProperty("title").GetString().Should().Be("Analysis not ready");
    }

    [Fact]
    public async Task Result_FailedJob_Returns409AnalysisFailed()
    {
        var jobId = await SeedJobAsync(_ownerId, AnalysisStatus.Failed);

        using var response = await _owner.GetAsync($"/api/v1/analysis/result/{jobId}");

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var problem = await ReadProblemAsync(response);
        problem.GetProperty("code").GetString().Should().Be(AnalysisJobErrorCodes.JobFailed);
        problem.GetProperty("title").GetString().Should().Be("Analysis failed");
    }

    [Theory]
    [InlineData(AnalysisStatus.Queued, AnalysisJobErrorCodes.NotReady)]
    [InlineData(AnalysisStatus.Running, AnalysisJobErrorCodes.NotReady)]
    [InlineData(AnalysisStatus.Failed, AnalysisJobErrorCodes.JobFailed)]
    public async Task Result_StoredPayloadBehindANonServedJobStatus_Returns409AndNeverServesIt(
        AnalysisStatus status,
        string expectedCode)
    {
        // The stored result exists but the lifecycle gate must win: queued/running → 409
        // ANALYSIS_NOT_READY, failed → 409 ANALYSIS_FAILED, and the payload is never returned.
        var payload = FixtureJson("pipeline-response.synthetic.valid-high.json");
        var jobId = await SeedJobAsync(_ownerId, status, payload);

        using var response = await _owner.GetAsync($"/api/v1/analysis/result/{jobId}");

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ReadProblemAsync(response)).GetProperty("code").GetString().Should().Be(expectedCode);
        await AssertNoStoredValueLeakAsync(response, payload);
    }

    [Fact]
    public async Task Result_SucceededWithoutStoredResult_Returns500AnalysisResultMissing()
    {
        var jobId = await SeedJobAsync(_ownerId, AnalysisStatus.Succeeded);

        using var response = await _owner.GetAsync($"/api/v1/analysis/result/{jobId}");

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var problem = await ReadProblemAsync(response);
        problem.GetProperty("code").GetString().Should().Be(AnalysisJobErrorCodes.ResultMissing);
        problem.GetProperty("title").GetString().Should().Be("Analysis result missing");
    }

    [Fact]
    public async Task Result_StoredHashMismatch_Returns500AnalysisResultIntegrityFailed()
    {
        var payload = FixtureJson("pipeline-response.synthetic.valid-high.json");
        var storedHash = new string('b', 64);
        var jobId = await SeedJobAsync(
            _ownerId,
            AnalysisStatus.Succeeded,
            payload,
            payloadHash: storedHash);

        using var response = await _owner.GetAsync($"/api/v1/analysis/result/{jobId}");

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var problem = await ReadProblemAsync(response);
        problem.GetProperty("code").GetString().Should().Be(AnalysisJobErrorCodes.ResultIntegrityFailed);
        problem.GetProperty("title").GetString().Should().Be("Analysis result integrity failure");
        await AssertNoStoredValueLeakAsync(response, payload, storedHash);
    }

    [Fact]
    public async Task Result_StoredSizeMismatch_Returns500AnalysisResultIntegrityFailed()
    {
        var payload = FixtureJson("pipeline-response.synthetic.valid-high.json");
        var jobId = await SeedJobAsync(
            _ownerId,
            AnalysisStatus.Succeeded,
            payload,
            sizeBytes: Encoding.UTF8.GetByteCount(payload) + 1);

        using var response = await _owner.GetAsync($"/api/v1/analysis/result/{jobId}");

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var problem = await ReadProblemAsync(response);
        problem.GetProperty("code").GetString().Should().Be(AnalysisJobErrorCodes.ResultIntegrityFailed);
        await AssertNoStoredValueLeakAsync(response, payload);
    }

    [Fact]
    public async Task Result_MalformedStoredHash_Returns500AnalysisResultIntegrityFailed()
    {
        var payload = FixtureJson("pipeline-response.synthetic.valid-high.json");
        var malformedHash = new string('z', 64);
        var jobId = await SeedJobAsync(
            _ownerId,
            AnalysisStatus.Succeeded,
            payload,
            persistedHashOverride: malformedHash);

        using var response = await _owner.GetAsync($"/api/v1/analysis/result/{jobId}");

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var problem = await ReadProblemAsync(response);
        problem.GetProperty("code").GetString().Should().Be(AnalysisJobErrorCodes.ResultIntegrityFailed);
        await AssertNoStoredValueLeakAsync(response, payload, malformedHash);
    }

    [Fact]
    public async Task Result_StoredPayloadNotJson_Returns500AnalysisResultMalformed()
    {
        var payload = "{ \"site_profile\": ";
        var jobId = await SeedJobAsync(_ownerId, AnalysisStatus.Succeeded, payload);

        using var response = await _owner.GetAsync($"/api/v1/analysis/result/{jobId}");

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var problem = await ReadProblemAsync(response);
        problem.GetProperty("code").GetString().Should().Be(AnalysisJobErrorCodes.ResultMalformed);
        problem.GetProperty("title").GetString().Should().Be("Stored analysis result is invalid");
        await AssertNoStoredValueLeakAsync(response, payload);
    }

    [Fact]
    public async Task Result_UnsupportedSchemaVersion_Returns500AnalysisResultSchemaUnsupported()
    {
        var payload = FixtureJson("pipeline-response.synthetic.unsupported-schema-version.json");
        var jobId = await SeedJobAsync(_ownerId, AnalysisStatus.Succeeded, payload);

        using var response = await _owner.GetAsync($"/api/v1/analysis/result/{jobId}");

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var problem = await ReadProblemAsync(response);
        problem.GetProperty("code").GetString().Should().Be(AnalysisJobErrorCodes.ResultSchemaUnsupported);
        problem.GetProperty("title").GetString().Should().Be("Unsupported analysis result schema");
        await AssertNoStoredValueLeakAsync(response, payload);
    }

    [Fact]
    public async Task Result_ContractInvalidPayload_Returns500AnalysisResultInvalid()
    {
        var payload = FixtureJson("pipeline-response.synthetic.missing-section.json");
        var jobId = await SeedJobAsync(_ownerId, AnalysisStatus.Succeeded, payload);

        using var response = await _owner.GetAsync($"/api/v1/analysis/result/{jobId}");

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var problem = await ReadProblemAsync(response);
        problem.GetProperty("code").GetString().Should().Be(AnalysisJobErrorCodes.ResultInvalid);
        problem.GetProperty("title").GetString().Should().Be("Stored analysis result is invalid");
        await AssertNoStoredValueLeakAsync(response, payload);
    }

    [Fact]
    public async Task Result_FullyValidStoredPayload_IsServedAsTheResponseRoot()
    {
        var storedJson = FixtureJson("pipeline-response.synthetic.valid-high.json");
        var jobId = await SeedJobAsync(_ownerId, AnalysisStatus.Succeeded, storedJson);

        using var response = await _owner.GetAsync($"/api/v1/analysis/result/{jobId}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        response.Content.Headers.ContentType.CharSet.Should().Be("utf-8");

        // The served document is the fully validated pipeline response re-serialized through the
        // strict contract options — never the raw stored text, never a wrapper.
        var served = await response.Content.ReadAsByteArrayAsync();
        var expected = PipelineResponseJson.SerializeToUtf8Bytes(PipelineResponseJson.Deserialize(storedJson));
        served.Should().Equal(expected);

        using var document = JsonDocument.Parse(served);
        var root = document.RootElement;
        root.GetProperty("_schema").GetProperty("version").GetString().Should().Be("2.0");
        root.GetProperty("site_profile").GetProperty("site_id").GetString().Should().Be("SITE-SYNTH-001");
        root.TryGetProperty("result", out _).Should().BeFalse("the pipeline response is the root, not a wrapper");
    }

    [Fact]
    public async Task Result_CompleteFixture_ContainsSchemaAllNineSectionsAndStringEnums()
    {
        var jobId = await SeedJobAsync(
            _ownerId,
            AnalysisStatus.Succeeded,
            FixtureJson("pipeline-response.synthetic.valid-high.json"));

        using var response = await _owner.GetAsync($"/api/v1/analysis/result/{jobId}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");

        var root = await ReadJsonAsync(response);
        root.GetProperty("_schema").GetProperty("version").GetString().Should().Be("2.0");

        string[] sections =
        [
            "site_profile",
            "analysis_results",
            "thermal_risk",
            "problem_areas",
            "cause_attribution",
            "recommendations",
            "expected_impact",
            "cost_estimate",
            "future_predictions",
        ];

        root.EnumerateObject().Select(property => property.Name)
            .Should().BeEquivalentTo(["_schema", .. sections],
                "the served document is the complete schema 2.0 response");
        root.GetProperty("site_profile").GetProperty("site_id").GetString().Should().Be("SITE-SYNTH-001");

        // Representative Pipeline contract enums are JSON strings with their contract names,
        // never integers.
        var confidence = root.GetProperty("_schema").GetProperty("data_confidence");
        confidence.ValueKind.Should().Be(JsonValueKind.String);
        confidence.GetString().Should().Be("HIGH");

        var conditionClass = root.GetProperty("thermal_risk").GetProperty("zone_scores")[0].GetProperty("condition_class");
        conditionClass.ValueKind.Should().Be(JsonValueKind.String);
        conditionClass.GetString().Should().Be("problem");

        var siteDominantCause = root.GetProperty("cause_attribution").GetProperty("site_dominant_cause");
        siteDominantCause.ValueKind.Should().Be(JsonValueKind.String);
        siteDominantCause.GetString().Should().Be("LST");

        var interventionPriority = root.GetProperty("recommendations")
            .GetProperty("zone_recommendations")[0].GetProperty("intervention_priority");
        interventionPriority.ValueKind.Should().Be(JsonValueKind.String);
        interventionPriority.GetString().Should().Be("immediate");
    }

    [Fact]
    public async Task Result_AdditiveFieldsFixture_PreservesTheAdditiveMemberInTheServedResponse()
    {
        var jobId = await SeedJobAsync(
            _ownerId,
            AnalysisStatus.Succeeded,
            FixtureJson("pipeline-response.synthetic.unknown-additive-fields.json"));

        using var response = await _owner.GetAsync($"/api/v1/analysis/result/{jobId}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var root = await ReadJsonAsync(response);
        root.GetProperty("thermal_risk").GetProperty("extra_diagnostics").GetProperty("note").GetString()
            .Should().Be("synthetic additive field",
                "the forward-compatibility policy keeps captured additive members in the re-serialized payload");
    }

    /// <summary>Test-only counter of read-surface invocations.</summary>
    private sealed class QueryServiceCallCounter
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public void Increment() => Interlocked.Increment(ref _count);
    }

    /// <summary>
    /// Delegating wrapper around the real EF query service: counts every call so the suite can
    /// prove that framework-generated responses (route mismatches, challenges) never reach the
    /// read surface, without replacing production behavior.
    /// </summary>
    private sealed class CountingAnalysisJobQueryService(
        IAnalysisJobQueryService inner,
        QueryServiceCallCounter counter) : IAnalysisJobQueryService
    {
        public Task EnsureProjectOwnedAsync(Guid ownerId, Guid projectId, CancellationToken cancellationToken)
        {
            counter.Increment();
            return inner.EnsureProjectOwnedAsync(ownerId, projectId, cancellationToken);
        }

        public Task<AnalysisJobStatusResponse> GetStatusAsync(Guid ownerId, Guid jobId, CancellationToken cancellationToken)
        {
            counter.Increment();
            return inner.GetStatusAsync(ownerId, jobId, cancellationToken);
        }

        public Task<ValidatedAnalysisResultContent> GetResultAsync(Guid ownerId, Guid jobId, CancellationToken cancellationToken)
        {
            counter.Increment();
            return inner.GetResultAsync(ownerId, jobId, cancellationToken);
        }
    }
}
