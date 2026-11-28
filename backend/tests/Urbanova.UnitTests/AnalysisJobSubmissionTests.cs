using System.Text.Json;
using FluentAssertions;
using Urbanova.Application.AnalysisJobs;
using Urbanova.Application.PipelineIntegration;
using Urbanova.Domain.Entities;

namespace Urbanova.UnitTests;

/// <summary>
/// Pure contract tests for durable analysis-job submission: canonical JSON, the versioned
/// project/mode/clip request hash, the validated submission request, and the closed four-field
/// 202 acknowledgement. No database, clock, environment or transport is involved.
/// </summary>
public sealed class AnalysisJobSubmissionTests
{
    private static readonly Guid ProjectId = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly Guid OtherProjectId = Guid.Parse("99999999-8888-7777-6666-555555555555");
    private static readonly Guid UserId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
    private static readonly Guid OtherUserId = Guid.Parse("ffffffff-eeee-dddd-cccc-bbbbbbbbbbbb");

    // ----- canonicalization -----

    [Fact]
    public void Canonicalize_SortsObjectKeysAndNormalizesNumbers_ButPreservesArrayOrder()
    {
        using var document = JsonDocument.Parse(
            """{ "b": 2.500, "a": [1, {"z": true, "y": null}], "c": "text" }""");

        var canonical = AnalysisJobRequestHasher.Canonicalize(document.RootElement);

        canonical.Should().Be("""{"a":[1,{"y":null,"z":true}],"b":2.5,"c":"text"}""");
    }

    [Fact]
    public void Canonicalize_IsIndependentOfMemberOrderAndWhitespace()
    {
        using var first = JsonDocument.Parse("""{ "b": 2, "a": { "d": 4, "c": 3 } }""");
        using var second = JsonDocument.Parse("""
        {
          "a": { "c": 3, "d": 4 },
          "b": 2
        }
        """);

        AnalysisJobRequestHasher.Canonicalize(first.RootElement)
            .Should().Be(AnalysisJobRequestHasher.Canonicalize(second.RootElement));
    }

    [Fact]
    public void Canonicalize_PreservesArrayOrder()
    {
        using var document = JsonDocument.Parse("""{ "polygon": [[1,2],[3,4]] }""");

        AnalysisJobRequestHasher.Canonicalize(document.RootElement)
            .Should().Be("""{"polygon":[[1,2],[3,4]]}""");
    }

    [Fact]
    public void Canonicalize_SerializesThePythonRequestWithItsSnakeCaseMembers()
    {
        var invocation = Invocation();

        var canonical = AnalysisJobRequestHasher.Canonicalize(invocation.Request);

        using var document = JsonDocument.Parse(canonical);
        document.RootElement.EnumerateObject().Select(property => property.Name)
            .Should().Equal(
                ["analysis_month", "analysis_year", "boundary_geojson", "config", "description", "project_name"]);
        document.RootElement.GetProperty("config").EnumerateObject().Select(property => property.Name)
            .Should().Equal(
                ["cell_size_m", "cloud_cover_max", "hotspot_min_tri", "hotspot_percentile",
                 "http_max_retries", "http_timeout_s"]);
        canonical.Should().NotContain("clip_to_boundary");
        canonical.Should().NotContain("include_satellite_pixels");
        canonical.Should().NotContain("project_id");
    }

    [Fact]
    public void Canonicalize_NullInput_Throws()
    {
        var act = () => AnalysisJobRequestHasher.Canonicalize((PythonAnalysisPipelineRequest)null!);

        act.Should().Throw<ArgumentNullException>();
    }

    // ----- request hash -----

    [Fact]
    public void ComputeRequestHash_IsDeterministicLowercaseSha256()
    {
        var canonical = """{"analysis_month":6,"analysis_year":2025}""";

        var hash = AnalysisJobRequestHasher.ComputeRequestHash(
            ProjectId, canonical, AiPipelineMode.Proxy, clipToBoundary: false);

        hash.Should().HaveLength(64).And.MatchRegex("^[0-9a-f]{64}$");
        AnalysisJobRequestHasher.ComputeRequestHash(ProjectId, canonical, AiPipelineMode.Proxy, false)
            .Should().Be(hash);
    }

    [Fact]
    public void ComputeRequestHash_CoversProjectModeClipAndPayload()
    {
        var canonical = """{"analysis_month":6,"analysis_year":2025}""";

        var baseline = AnalysisJobRequestHasher.ComputeRequestHash(
            ProjectId, canonical, AiPipelineMode.Proxy, clipToBoundary: false);

        AnalysisJobRequestHasher.ComputeRequestHash(
                OtherProjectId, canonical, AiPipelineMode.Proxy, clipToBoundary: false)
            .Should().NotBe(baseline);
        AnalysisJobRequestHasher.ComputeRequestHash(
                ProjectId, canonical, AiPipelineMode.Satellite, clipToBoundary: false)
            .Should().NotBe(baseline);
        AnalysisJobRequestHasher.ComputeRequestHash(
                ProjectId, canonical, AiPipelineMode.Proxy, clipToBoundary: true)
            .Should().NotBe(baseline);
        AnalysisJobRequestHasher.ComputeRequestHash(
                ProjectId, canonical + " ", AiPipelineMode.Proxy, clipToBoundary: false)
            .Should().NotBe(baseline);
    }

    [Fact]
    public void ComputeRequestHash_RejectsMissingContext()
    {
        var missingProject = () => AnalysisJobRequestHasher.ComputeRequestHash(
            Guid.Empty, """{"a":1}""", AiPipelineMode.Proxy, false);
        var missingPayload = () => AnalysisJobRequestHasher.ComputeRequestHash(
            ProjectId, " ", AiPipelineMode.Proxy, false);
        var unknownMode = () => AnalysisJobRequestHasher.ComputeRequestHash(
            ProjectId, """{"a":1}""", (AiPipelineMode)42, false);

        missingProject.Should().Throw<ArgumentException>().WithParameterName("projectId");
        missingPayload.Should().Throw<ArgumentException>().WithParameterName("canonicalRequestJson");
        unknownMode.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("pipelineMode");
    }

    // ----- submission request -----

    [Fact]
    public void SubmissionRequest_CapturesCanonicalPayloadAndHash_AndExcludesTheUserFromTheHash()
    {
        var invocation = Invocation();
        var first = AnalysisJobSubmissionRequest.Create(ProjectId, UserId, invocation, AiPipelineMode.Proxy);
        var otherUser = AnalysisJobSubmissionRequest.Create(
            ProjectId, OtherUserId, invocation, AiPipelineMode.Proxy);

        first.RequestJson.Should().Be(AnalysisJobRequestHasher.Canonicalize(invocation.Request));
        first.RequestHash.Should().Be(AnalysisJobRequestHasher.ComputeRequestHash(
            ProjectId, first.RequestJson, AiPipelineMode.Proxy, invocation.ClipToBoundary));
        first.PipelineMode.Should().Be(AiPipelineMode.Proxy);
        first.ClipToBoundary.Should().BeFalse();

        otherUser.RequestHash.Should().Be(first.RequestHash,
            "the submitting user is part of the idempotency key, not the request hash");
        AnalysisJob.ComputeActiveIdempotencyKey(OtherUserId, ProjectId, otherUser.RequestHash)
            .Should().NotBe(AnalysisJob.ComputeActiveIdempotencyKey(UserId, ProjectId, first.RequestHash));
    }

    [Fact]
    public void SubmissionRequest_RequiresProjectAndUser()
    {
        var invocation = Invocation();

        var missingProject = () => AnalysisJobSubmissionRequest.Create(
            Guid.Empty, UserId, invocation, AiPipelineMode.Proxy);
        var missingUser = () => AnalysisJobSubmissionRequest.Create(
            ProjectId, Guid.Empty, invocation, AiPipelineMode.Proxy);

        missingProject.Should().Throw<ArgumentException>().WithParameterName("projectId");
        missingUser.Should().Throw<ArgumentException>().WithParameterName("requestedByUserId");
    }

    [Fact]
    public void SubmissionRequest_RequiresAConsistentDefinedMode()
    {
        var satelliteInvocation = Invocation(AiPipelineMode.Satellite);
        var proxyInvocation = Invocation(AiPipelineMode.Proxy);

        var inconsistent = () => AnalysisJobSubmissionRequest.Create(
            ProjectId, UserId, satelliteInvocation, AiPipelineMode.Proxy);
        var unknown = () => AnalysisJobSubmissionRequest.Create(
            ProjectId, UserId, proxyInvocation, (AiPipelineMode)42);

        inconsistent.Should().Throw<ArgumentException>().WithParameterName("invocation");
        unknown.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("pipelineMode");
    }

    // ----- 202 response -----

    [Fact]
    public void SubmissionResponse_ExposesExactlyFourSnakeCaseFields()
    {
        var jobId = Guid.NewGuid();
        var response = AnalysisJobSubmissionResponse.Create(jobId, AnalysisJobStatusMapper.Queued);

        response.JobId.Should().Be(jobId);
        response.Status.Should().Be("queued");
        response.StatusUrl.Should().Be($"/api/v1/analysis/status/{jobId}");
        response.ResultUrl.Should().Be($"/api/v1/analysis/result/{jobId}");

        using var document = JsonDocument.Parse(JsonSerializer.Serialize(response));
        document.RootElement.EnumerateObject().Select(property => property.Name)
            .Should().Equal(["job_id", "status", "status_url", "result_url"]);
        document.RootElement.EnumerateObject().Should().HaveCount(4);
    }

    [Fact]
    public void SubmissionResponse_RejectsMissingIdentityOrStatus()
    {
        var missingJob = () => AnalysisJobSubmissionResponse.Create(Guid.Empty, "queued");
        var missingStatus = () => AnalysisJobSubmissionResponse.Create(Guid.NewGuid(), " ");

        missingJob.Should().Throw<ArgumentException>().WithParameterName("jobId");
        missingStatus.Should().Throw<ArgumentException>().WithParameterName("status");
    }

    private static PythonAnalysisPipelineInvocation Invocation(
        AiPipelineMode mode = AiPipelineMode.Proxy,
        bool clipToBoundary = false)
    {
        using var boundary = JsonDocument.Parse(
            """{"type":"Feature","properties":{"site_id":"SITE-1"},"geometry":{"type":"Polygon","coordinates":[[[31.45,30.02],[31.50,30.02],[31.50,30.06],[31.45,30.06],[31.45,30.02]]]}}""");

        return new PythonAnalysisPipelineInvocation
        {
            Request = new PythonAnalysisPipelineRequest
            {
                ProjectName = $"Project-{ProjectId:D}",
                BoundaryGeoJson = boundary.RootElement.Clone(),
                AnalysisYear = 2025,
                AnalysisMonth = 6,
                Description = string.Empty,
                Config = new PythonAnalysisPipelineConfig
                {
                    CellSizeM = 30,
                    CloudCoverMax = 20,
                    HotspotPercentile = 85,
                    HotspotMinTri = 0.5,
                    HttpMaxRetries = 3,
                    HttpTimeoutS = 30,
                },
            },
            IncludeSatellitePixels = mode == AiPipelineMode.Satellite,
            ClipToBoundary = clipToBoundary,
        };
    }
}
