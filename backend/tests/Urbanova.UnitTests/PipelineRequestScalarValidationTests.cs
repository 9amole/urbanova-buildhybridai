using FluentAssertions;
using Urbanova.Application.PipelineIntegration;
using Urbanova.Infrastructure.Pipeline;

namespace Urbanova.UnitTests;

/// <summary>
/// Root scalar field contract tests for the scientific analysis request (BACKEND_API_SPEC.md §1):
/// grid resolution, analysis year, analysis month and clip-to-boundary accept exactly the
/// documented JSON values; wrong JSON types and wrong values use different stable codes; findings
/// are reported in deterministic contract order. Null/default semantics live in
/// <see cref="PipelineRequestDefaultsTests"/>.
/// </summary>
public sealed class PipelineRequestScalarValidationTests
{
    private static readonly DateTimeOffset UtcNow = new(2026, 10, 18, 20, 30, 0, TimeSpan.Zero);

    private const string MinimalFeature = """{"type":"Feature","properties":{"site_id":"S","site_name":"N","governorate":"G","district":"D"},"geometry":{"type":"Polygon","coordinates":[[[0,0],[1,0],[1,1],[0,0]]]}}""";

    // ---------------------------------------------------------------- grid_resolution_m

    [Theory]
    [InlineData("10", 10)]
    [InlineData("30", 30)]
    [InlineData("500.5", 500.5)]
    [InlineData("999.999", 999.999)]
    [InlineData("1e1", 10)]
    [InlineData("1e3", 1000)]
    public void GridResolutionsInsideTheApprovedRange_AreAccepted(string rawValue, double expected)
    {
        var result = Parse(RequestWith("\"grid_resolution_m\": " + rawValue));

        result.IsValid.Should().BeTrue();
        result.EffectiveRequest!.GridResolutionM.Should().Be(expected);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("0.0")]
    [InlineData("-1")]
    [InlineData("-0.5")]
    [InlineData("9.999")]
    [InlineData("1000.001")]
    [InlineData("12345.678")]
    [InlineData("1e400")]
    public void GridResolutionsOutsideTheApprovedRange_AreRejectedWithTheValueCode(string rawValue)
    {
        var result = Parse(RequestWith("\"grid_resolution_m\": " + rawValue));

        AssertSingleContractError(result, PipelineRequestValidationCodes.GridResolutionInvalid, "$.grid_resolution_m");
        result.Errors[0].Message.Should().Be("grid_resolution_m must be a finite number between 10 and 1000 (inclusive).");
    }

    [Theory]
    [InlineData("\"30\"")]
    [InlineData("true")]
    [InlineData("false")]
    [InlineData("[]")]
    [InlineData("{}")]
    public void WrongJsonTypeForGridResolution_UsesTheTypeCode_NotTheValueCode(string rawValue)
    {
        var result = Parse(RequestWith("\"grid_resolution_m\": " + rawValue));

        AssertSingleContractError(result, PipelineRequestValidationCodes.FieldTypeInvalid, "$.grid_resolution_m");
        result.Errors[0].Message.Should().Be("grid_resolution_m must be a JSON number.");
    }

    [Fact]
    public void GridResolution_ExplicitNull_DefaultsInsteadOfFailing()
    {
        var result = Parse(RequestWith("\"grid_resolution_m\": null"));

        result.IsValid.Should().BeTrue();
        result.EffectiveRequest!.GridResolutionM.Should().Be(30);
    }

    // ---------------------------------------------------------------- analysis_year

    [Theory]
    [InlineData("2013", 2013)]
    [InlineData("2025", 2025)]
    [InlineData("2026", 2026)]
    [InlineData("2030", 2030)]
    public void YearsInsideTheApprovedRange_AreAccepted(string rawValue, int expected)
    {
        var result = Parse(RequestWith("\"analysis_year\": " + rawValue));

        result.IsValid.Should().BeTrue();
        result.EffectiveRequest!.AnalysisYear.Should().Be(expected);
    }

    /// <summary>
    /// Conservative integer policy: decimal/exponent spellings of integral values (2026.0,
    /// 2.026e3), overflowing literals and years outside 2013-2030 are rejected; only plain
    /// integer literals inside the approved window are accepted.
    /// </summary>
    [Theory]
    [InlineData("0")]
    [InlineData("-0")]
    [InlineData("-1")]
    [InlineData("2012")]
    [InlineData("2031")]
    [InlineData("2026.0")]
    [InlineData("2.026e3")]
    [InlineData("2026.5")]
    [InlineData("2147483647")]
    [InlineData("2147483648")]
    [InlineData("99999999999999999999")]
    public void YearsOutsideTheApprovedRangeOrNotPlainIntegers_AreRejected(string rawValue)
    {
        var result = Parse(RequestWith("\"analysis_year\": " + rawValue));

        AssertSingleContractError(result, PipelineRequestValidationCodes.AnalysisYearInvalid, "$.analysis_year");
        result.Errors[0].Message.Should().Be("analysis_year must be an integer between 2013 and 2030 (inclusive).");
    }

    [Theory]
    [InlineData("\"2026\"")]
    [InlineData("true")]
    [InlineData("[]")]
    [InlineData("{}")]
    public void WrongJsonTypeForYear_UsesTheTypeCode(string rawValue)
    {
        var result = Parse(RequestWith("\"analysis_year\": " + rawValue));

        AssertSingleContractError(result, PipelineRequestValidationCodes.FieldTypeInvalid, "$.analysis_year");
        result.Errors[0].Message.Should().Be("analysis_year must be a JSON number.");
    }

    // ---------------------------------------------------------------- analysis_month

    [Theory]
    [InlineData("1", 1)]
    [InlineData("6", 6)]
    [InlineData("12", 12)]
    public void MonthsInRange_AreAccepted(string rawValue, int expected)
    {
        var result = Parse(RequestWith("\"analysis_month\": " + rawValue));

        result.IsValid.Should().BeTrue();
        result.EffectiveRequest!.AnalysisMonth.Should().Be(expected);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("13")]
    [InlineData("-1")]
    [InlineData("10.0")]
    [InlineData("1e1")]
    [InlineData("2147483648")]
    public void MonthsOutsideOneToTwelve_OrNotPlainIntegers_AreRejected(string rawValue)
    {
        var result = Parse(RequestWith("\"analysis_month\": " + rawValue));

        AssertSingleContractError(result, PipelineRequestValidationCodes.AnalysisMonthInvalid, "$.analysis_month");
        result.Errors[0].Message.Should().Be("analysis_month must be an integer between 1 and 12 (inclusive).");
    }

    [Theory]
    [InlineData("\"10\"")]
    [InlineData("true")]
    [InlineData("[]")]
    [InlineData("{}")]
    public void WrongJsonTypeForMonth_UsesTheTypeCode(string rawValue)
    {
        var result = Parse(RequestWith("\"analysis_month\": " + rawValue));

        AssertSingleContractError(result, PipelineRequestValidationCodes.FieldTypeInvalid, "$.analysis_month");
        result.Errors[0].Message.Should().Be("analysis_month must be a JSON number.");
    }

    // ---------------------------------------------------------------- clip_to_boundary

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void BooleanClipFlags_AreAccepted(string rawValue, bool expected)
    {
        var result = Parse(RequestWith("\"clip_to_boundary\": " + rawValue));

        result.IsValid.Should().BeTrue();
        result.EffectiveRequest!.ClipToBoundary.Should().Be(expected);
    }

    [Theory]
    [InlineData("\"true\"")]
    [InlineData("1")]
    [InlineData("0")]
    [InlineData("{}")]
    [InlineData("[]")]
    public void NonBooleanClipFlags_AreRejected(string rawValue)
    {
        var result = Parse(RequestWith("\"clip_to_boundary\": " + rawValue));

        AssertSingleContractError(result, PipelineRequestValidationCodes.ClipToBoundaryInvalid, "$.clip_to_boundary");
        result.Errors[0].Message.Should().Be("clip_to_boundary must be a JSON boolean (true or false).");
    }

    // ---------------------------------------------------------------- ordering

    [Fact]
    public void EveryInvalidScalar_IsReportedOnce_InRootContractOrder()
    {
        var result = Parse("""{ "grid_resolution_m": 0, "analysis_year": 0, "analysis_month": 13, "clip_to_boundary": "yes", "data_confidence_override": "HIGH" }""");

        result.IsValid.Should().BeFalse();
        result.EffectiveRequest.Should().BeNull("nothing is partially materialized when any field is invalid");

        result.Errors.Select(error => error.Code).Should().Equal(
            PipelineRequestValidationCodes.SiteGeoJsonRequired,
            PipelineRequestValidationCodes.GridResolutionInvalid,
            PipelineRequestValidationCodes.AnalysisYearInvalid,
            PipelineRequestValidationCodes.AnalysisMonthInvalid,
            PipelineRequestValidationCodes.ClipToBoundaryInvalid,
            PipelineRequestValidationCodes.ConfidenceOverrideForbidden);

        result.Errors.Select(error => error.FieldPath).Should().Equal(
            "$.site_geojson",
            "$.grid_resolution_m",
            "$.analysis_year",
            "$.analysis_month",
            "$.clip_to_boundary",
            "$.data_confidence_override");
    }

    [Fact]
    public void WrongTypeVersusWrongValue_UseDifferentCodes_ForTheSameField()
    {
        var wrongType = Parse(RequestWith("\"analysis_month\": \"10\""));
        wrongType.Errors.Should().ContainSingle();
        wrongType.Errors[0].Code.Should().Be(PipelineRequestValidationCodes.FieldTypeInvalid);

        var wrongValue = Parse(RequestWith("\"analysis_month\": 10.5"));
        wrongValue.Errors.Should().ContainSingle();
        wrongValue.Errors[0].Code.Should().Be(PipelineRequestValidationCodes.AnalysisMonthInvalid);
    }

    [Fact]
    public void ValidScalars_DoNotProduceErrors_AndAreFullyMaterialized()
    {
        var result = Parse(RequestWith(
            "\"grid_resolution_m\": 12.5, \"analysis_year\": 2030, \"analysis_month\": 3, \"clip_to_boundary\": true"));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();

        var effective = result.EffectiveRequest!;
        effective.GridResolutionM.Should().Be(12.5);
        effective.AnalysisYear.Should().Be(2030);
        effective.AnalysisMonth.Should().Be(3);
        effective.ClipToBoundary.Should().BeTrue();
        effective.DataConfidenceOverride.Should().BeNull();
    }

    private static PipelineRequestParseResult Parse(string json)
        => PipelineRequestJson.Parse(json, UtcNow);

    private static string RequestWith(string additionalMembers)
        => "{ \"site_geojson\": " + MinimalFeature + ", " + additionalMembers + " }";

    private static void AssertSingleContractError(PipelineRequestParseResult result, string code, string path)
    {
        result.IsValid.Should().BeFalse();
        result.SubmittedRequest.Should().NotBeNull("the JSON parsed; only a field value is invalid");
        result.EffectiveRequest.Should().BeNull();
        result.Errors.Should().ContainSingle();
        result.Errors[0].Code.Should().Be(code);
        result.Errors[0].FieldPath.Should().Be(path);
    }
}
