using System.Globalization;
using System.Text.Json;
using FluentAssertions;
using Urbanova.Application.PipelineIntegration;
using Urbanova.Infrastructure.Pipeline;

namespace Urbanova.UnitTests;

/// <summary>
/// Deterministic default materialization tests for the scientific analysis request
/// (BACKEND_API_SPEC.md §1): missing and explicit-null optional fields, the single supplied UTC
/// instant that drives both the analysis year and month defaults, and the null-only
/// <c>data_confidence_override</c> reservation. No sleep or clock tolerance is involved: the
/// UTC instant is always passed in explicitly.
/// </summary>
public sealed class PipelineRequestDefaultsTests
{
    private static readonly DateTimeOffset UtcNow = new(2026, 10, 18, 20, 30, 0, TimeSpan.Zero);

    private const string MinimalFeature = """{"type":"Feature","properties":{"site_id":"S","site_name":"N","governorate":"G","district":"D"},"geometry":{"type":"Polygon","coordinates":[[[0,0],[1,0],[1,1],[0,0]]]}}""";

    public static TheoryData<string, int, int> UtcInstantCases => new()
    {
        { "2026-10-18T20:30:00+00:00", 2026, 10 },
        { "2025-12-31T23:59:59+00:00", 2025, 12 },
        { "2026-01-01T00:30:00+02:00", 2025, 12 },
        { "2026-08-31T23:30:00-03:00", 2026, 9 },
    };

    [Fact]
    public void MissingOptionalFields_MaterializeDocumentedDefaults()
    {
        var result = PipelineRequestJson.Parse(RequestWith(), UtcNow);

        result.IsValid.Should().BeTrue();
        var effective = result.EffectiveRequest!;
        effective.GridResolutionM.Should().Be(30, "the documented default grid resolution is 30 m");
        effective.AnalysisYear.Should().Be(2026, "the default year comes from the supplied UTC instant");
        effective.AnalysisMonth.Should().Be(10, "the default month comes from the supplied UTC instant");
        effective.ClipToBoundary.Should().BeFalse("the documented default is false");
        effective.DataConfidenceOverride.Should().BeNull("the reserved field defaults to null");
    }

    [Fact]
    public void ExplicitNullOptionalFields_MaterializeDocumentedDefaults()
    {
        var result = PipelineRequestJson.Parse(
            RequestWith(
                "\"grid_resolution_m\": null, \"analysis_year\": null, \"analysis_month\": null, " +
                "\"clip_to_boundary\": null, \"data_confidence_override\": null"),
            UtcNow);

        result.IsValid.Should().BeTrue();
        var effective = result.EffectiveRequest!;
        effective.GridResolutionM.Should().Be(30);
        effective.AnalysisYear.Should().Be(2026);
        effective.AnalysisMonth.Should().Be(10);
        effective.ClipToBoundary.Should().BeFalse();
        effective.DataConfidenceOverride.Should().BeNull();
    }

    [Fact]
    public void ExplicitValues_OverrideDefaults()
    {
        var result = PipelineRequestJson.Parse(
            RequestWith(
                "\"grid_resolution_m\": 12.5, \"analysis_year\": 2030, \"analysis_month\": 3, " +
                "\"clip_to_boundary\": true, \"data_confidence_override\": null"),
            UtcNow);

        result.IsValid.Should().BeTrue();
        var effective = result.EffectiveRequest!;
        effective.GridResolutionM.Should().Be(12.5);
        effective.AnalysisYear.Should().Be(2030);
        effective.AnalysisMonth.Should().Be(3);
        effective.ClipToBoundary.Should().BeTrue();
        effective.DataConfidenceOverride.Should().BeNull();
    }

    [Theory]
    [MemberData(nameof(UtcInstantCases))]
    public void MissingYearAndMonth_DefaultFromTheSingleSuppliedUtcInstant(
        string instant,
        int expectedYear,
        int expectedMonth)
    {
        var utcNow = DateTimeOffset.Parse(instant, CultureInfo.InvariantCulture);

        var result = PipelineRequestJson.Parse(RequestWith(), utcNow);

        result.IsValid.Should().BeTrue();
        result.EffectiveRequest!.AnalysisYear.Should().Be(expectedYear);
        result.EffectiveRequest.AnalysisMonth.Should().Be(expectedMonth);
    }

    [Fact]
    public void ExplicitYear_DoesNotChangeTheClockDerivedMonth()
    {
        var result = PipelineRequestJson.Parse(RequestWith("\"analysis_year\": 2030"), UtcNow);

        result.IsValid.Should().BeTrue();
        result.EffectiveRequest!.AnalysisYear.Should().Be(2030);
        result.EffectiveRequest.AnalysisMonth.Should().Be(10, "the same supplied instant still supplies the month");
    }

    [Fact]
    public void ConfidenceOverrideMissing_BecomesNull()
    {
        var result = PipelineRequestJson.Parse(RequestWith(), UtcNow);

        result.IsValid.Should().BeTrue();
        result.EffectiveRequest!.DataConfidenceOverride.Should().BeNull();
    }

    [Fact]
    public void ConfidenceOverrideExplicitNull_RemainsNull()
    {
        var result = PipelineRequestJson.Parse(RequestWith("\"data_confidence_override\": null"), UtcNow);

        result.IsValid.Should().BeTrue();
        result.EffectiveRequest!.DataConfidenceOverride.Should().BeNull();
    }

    [Theory]
    [InlineData("\"HIGH\"")]
    [InlineData("\"MEDIUM\"")]
    [InlineData("\"LOW\"")]
    [InlineData("\"high\"")]
    [InlineData("1")]
    [InlineData("true")]
    [InlineData("[\"HIGH\"]")]
    [InlineData("{\"level\":\"HIGH\"}")]
    public void ConfidenceOverrideNonNullValues_AreForbidden(string rawValue)
    {
        var result = PipelineRequestJson.Parse(RequestWith("\"data_confidence_override\": " + rawValue), UtcNow);

        result.IsValid.Should().BeFalse();
        result.EffectiveRequest.Should().BeNull();
        result.SubmittedRequest.Should().NotBeNull();
        result.Errors.Should().ContainSingle();
        result.Errors[0].Code.Should().Be(PipelineRequestValidationCodes.ConfidenceOverrideForbidden);
        result.Errors[0].FieldPath.Should().Be("$.data_confidence_override");
        result.Errors[0].Message.Should().Be("data_confidence_override is not permitted yet.");
    }

    [Fact]
    public void Validator_CanBeUsedDirectly_AndMaterializesDefaultsFromUndefinedMembers()
    {
        using var document = JsonDocument.Parse(MinimalFeature);
        var request = new PipelineAnalysisRequest { SiteGeoJson = document.RootElement.Clone() };

        var result = new PipelineRequestValidator().Validate(request, UtcNow);

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
        var effective = result.EffectiveRequest!;
        effective.GridResolutionM.Should().Be(30);
        effective.AnalysisYear.Should().Be(2026);
        effective.AnalysisMonth.Should().Be(10);
        effective.ClipToBoundary.Should().BeFalse();
        effective.DataConfidenceOverride.Should().BeNull();
    }

    [Fact]
    public void Validator_NullRequest_ThrowsForProgrammerMisuse()
    {
        var validator = new PipelineRequestValidator();

        var act = () => validator.Validate(null!, UtcNow);

        act.Should().Throw<ArgumentNullException>();
    }

    private static string RequestWith(string additionalMembers = "")
        => "{ \"site_geojson\": " + MinimalFeature
            + (additionalMembers.Length == 0 ? string.Empty : ", " + additionalMembers)
            + " }";
}
