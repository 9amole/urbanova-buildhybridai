using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Urbanova.Application.PipelineIntegration;

namespace Urbanova.UnitTests;

/// <summary>
/// Contract tests for the pure mapping from the validated public Backend request to the exact
/// Python <c>AnalysisRequestSchema</c> body plus the runner's separate
/// <c>include_satellite_pixels</c> argument. The synthetic fixture is sanitized: no credentials,
/// paths, job/output fields, clip flag, confidence override or mode flag appear in the body.
/// </summary>
public sealed class PipelineRequestMapperTests
{
    private static readonly Guid ProjectId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private static readonly DateTimeOffset UtcNow = new(2026, 10, 18, 20, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Map_ProducesTheExactSanitizedPythonBody()
    {
        var effective = EffectiveRequestFromFixture();
        var execution = PipelineAnalysisExecutionRequest.Create(
            ProjectId, projectName: null, effective, new AiPipelineOptions());

        var invocation = PipelineRequestMapper.Map(execution);

        var actual = JsonNode.Parse(Serialize(invocation.Request));
        var expected = JsonNode.Parse(PipelineFixtures.ReadRaw(PipelineFixtures.ProxyRequest));

        JsonNode.DeepEquals(actual, expected).Should().BeTrue(
            "the mapper must emit exactly AnalysisRequestSchema's six members and config subset");
    }

    [Fact]
    public void Map_CopiesTheEffectiveScientificRequestVerbatim()
    {
        var effective = new PipelineAnalysisEffectiveRequest
        {
            SiteGeoJson = Feature().Clone(),
            GridResolutionM = 42.5,
            AnalysisYear = 2015,
            AnalysisMonth = 2,
            ClipToBoundary = true,
            DataConfidenceOverride = null,
        };

        var request = PipelineRequestMapper.Map(Execution(effective)).Request;

        request.BoundaryGeoJson.GetRawText().Should().Be(effective.SiteGeoJson.GetRawText(),
            "the public site_geojson is never merged, wrapped or reinterpreted");
        request.AnalysisYear.Should().Be(2015);
        request.AnalysisMonth.Should().Be(2);
        request.Config.CellSizeM.Should().Be(42.5);
    }

    [Fact]
    public void Map_UsesServerOwnedOptions_NotPublicRequestBodyFields()
    {
        var options = new AiPipelineOptions
        {
            Mode = AiPipelineMode.Satellite,
            CloudCoverMax = 31.5,
            HotspotPercentile = 90,
            HotspotMinTri = 0.6,
            HttpMaxRetries = 5,
            HttpTimeoutSeconds = 12.5,
        };

        var invocation = PipelineRequestMapper.Map(Execution(EffectiveRequestFromFixture(), options));

        invocation.Request.Config.Should().BeEquivalentTo(new PythonAnalysisPipelineConfig
        {
            CellSizeM = 30,
            CloudCoverMax = 31.5,
            HotspotPercentile = 90,
            HotspotMinTri = 0.6,
            HttpMaxRetries = 5,
            HttpTimeoutS = 12.5,
        });
        invocation.IncludeSatellitePixels.Should().BeTrue();
    }

    [Theory]
    [InlineData(AiPipelineMode.Proxy, false)]
    [InlineData(AiPipelineMode.Satellite, true)]
    public void Mode_MapsOnlyToTheSeparateIncludeSatellitePixelsArgument(
        AiPipelineMode mode,
        bool expectedIncludeSatellitePixels)
    {
        var options = new AiPipelineOptions { Mode = mode };

        var invocation = PipelineRequestMapper.Map(Execution(EffectiveRequestFromFixture(), options));

        invocation.IncludeSatellitePixels.Should().Be(expectedIncludeSatellitePixels);

        var body = Serialize(invocation.Request);
        body.Should().NotContain("include_satellite_pixels",
            "the Python runner takes this value as a separate function argument, not a body member");
        body.Should().NotContain("mode");
    }

    [Fact]
    public void ClipFlag_IsCarriedOnTheEnvelope_ButNeverSerializedIntoThePythonBody()
    {
        var effective = new PipelineAnalysisEffectiveRequest
        {
            SiteGeoJson = Feature().Clone(),
            GridResolutionM = 30,
            AnalysisYear = 2026,
            AnalysisMonth = 10,
            ClipToBoundary = true,
            DataConfidenceOverride = null,
        };

        var invocation = PipelineRequestMapper.Map(Execution(effective));

        invocation.ClipToBoundary.Should().BeTrue(
            "the validated public flag is not silently discarded; the future adapter can inspect it");
        Serialize(invocation.Request).Should().NotContain("clip_to_boundary",
            "AnalysisRequestSchema has no clip member and the current runner hardcodes false");
    }

    [Fact]
    public void NullOnlyConfidenceOverride_IsNeverSerialized()
    {
        var invocation = PipelineRequestMapper.Map(Execution(EffectiveRequestFromFixture()));

        Serialize(invocation.Request).Should().NotContain("data_confidence_override",
            "the public field is reserved and null-only in this phase");
    }

    [Fact]
    public void SerializedBody_ContainsOnlyTheApprovedPythonMembers()
    {
        using var document = JsonDocument.Parse(Serialize(
            PipelineRequestMapper.Map(Execution(EffectiveRequestFromFixture())).Request));

        document.RootElement.EnumerateObject().Select(property => property.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .Should().Equal(
                ["analysis_month", "analysis_year", "boundary_geojson", "config", "description", "project_name"]);

        document.RootElement.GetProperty("config").EnumerateObject()
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .Should().Equal(
                ["cell_size_m", "cloud_cover_max", "hotspot_min_tri", "hotspot_percentile", "http_max_retries", "http_timeout_s"]);

        var raw = document.RootElement.GetRawText();
        foreach (var forbidden in new[]
        {
            "project_id", "job_id", "output", "path", "credential", "token", "password",
            "secret", "clip_to_boundary", "data_confidence_override", "include_satellite_pixels",
        })
        {
            raw.Should().NotContain(forbidden, "the Python body is sanitized and exact");
        }
    }

    [Fact]
    public void ProjectName_UsesTheDeterministicFallback_WhenNoCanonicalNameIsAvailable()
    {
        var execution = PipelineAnalysisExecutionRequest.Create(
            ProjectId, projectName: null, EffectiveRequestFromFixture(), new AiPipelineOptions());

        execution.ProjectName.Should().Be("Project-11111111-1111-1111-1111-111111111111");
        PipelineRequestMapper.Map(execution).Request.ProjectName.Should().Be(execution.ProjectName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ProjectName_BlankValuesUseTheFallback(string projectName)
    {
        var execution = PipelineAnalysisExecutionRequest.Create(
            ProjectId, projectName, EffectiveRequestFromFixture(), new AiPipelineOptions());

        execution.ProjectName.Should().Be($"Project-{ProjectId:D}");
    }

    [Fact]
    public void ProjectName_ExplicitCanonicalValueIsPreserved()
    {
        var execution = PipelineAnalysisExecutionRequest.Create(
            ProjectId, "New Cairo Development", EffectiveRequestFromFixture(), new AiPipelineOptions());

        execution.ProjectName.Should().Be("New Cairo Development");
        PipelineRequestMapper.Map(execution).Request.ProjectName.Should().Be("New Cairo Development");
    }

    [Fact]
    public void Mapping_IsDeterministic_AndDoesNotMutateItsInputs()
    {
        var options = new AiPipelineOptions();
        var effective = EffectiveRequestFromFixture();
        var execution = PipelineAnalysisExecutionRequest.Create(ProjectId, null, effective, options);

        var first = Serialize(PipelineRequestMapper.Map(execution).Request);
        var second = Serialize(PipelineRequestMapper.Map(execution).Request);

        second.Should().Be(first, "mapping is pure and deterministic");
        options.Should().BeEquivalentTo(new AiPipelineOptions());
        effective.GridResolutionM.Should().Be(30);
        effective.AnalysisYear.Should().Be(2026);
    }

    [Fact]
    public void MapperCopiesOptions_SoLaterMutationCannotChangeAnAlreadyMappedRequest()
    {
        var options = new AiPipelineOptions { CloudCoverMax = 25 };
        var invocation = PipelineRequestMapper.Map(Execution(EffectiveRequestFromFixture(), options));

        options.CloudCoverMax = 99;

        invocation.Request.Config.CloudCoverMax.Should().Be(25);
    }

    [Fact]
    public void ExecutionRequest_RejectsProgrammerMisuse()
    {
        var effective = EffectiveRequestFromFixture();
        var options = new AiPipelineOptions();

        FluentActions.Invoking(() => PipelineAnalysisExecutionRequest.Create(
                Guid.Empty, null, effective, options))
            .Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => PipelineAnalysisExecutionRequest.Create(
                ProjectId, null, null!, options))
            .Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => PipelineAnalysisExecutionRequest.Create(
                ProjectId, null, effective, null!))
            .Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => PipelineRequestMapper.Map(null!))
            .Should().Throw<ArgumentNullException>();
    }

    private static PipelineAnalysisExecutionRequest Execution(
        PipelineAnalysisEffectiveRequest effective,
        AiPipelineOptions? options = null)
        => PipelineAnalysisExecutionRequest.Create(
            ProjectId, projectName: null, effective, options ?? new AiPipelineOptions());

    private static PipelineAnalysisEffectiveRequest EffectiveRequestFromFixture()
    {
        using var document = JsonDocument.Parse(PipelineFixtures.ReadRaw(PipelineFixtures.ProxyRequest));

        return new PipelineAnalysisEffectiveRequest
        {
            SiteGeoJson = document.RootElement.GetProperty("boundary_geojson").Clone(),
            GridResolutionM = 30,
            AnalysisYear = 2026,
            AnalysisMonth = 10,
            ClipToBoundary = false,
            DataConfidenceOverride = null,
        };
    }

    private static JsonElement Feature()
    {
        using var document = JsonDocument.Parse(
            """{"type":"Feature","properties":{"site_id":"SITE-SYNTH-001","site_name":"Synthetic Site","governorate":"Synthetic Governorate","district":"Synthetic District"},"geometry":{"type":"Polygon","coordinates":[[[31.00,30.00],[31.01,30.00],[31.01,30.01],[31.00,30.01],[31.00,30.00]]]}}""");
        return document.RootElement.Clone();
    }

    private static string Serialize(PythonAnalysisPipelineRequest request)
        => JsonSerializer.Serialize(request);
}
