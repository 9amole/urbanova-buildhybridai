using System.Reflection;
using FluentAssertions;
using Urbanova.Api.Analysis;
using Urbanova.Application.PipelineIntegration;

namespace Urbanova.UnitTests;

/// <summary>
/// Request-finding → HTTP mapping tests: structural failures are 400s, the size limit is a 413,
/// every other contract violation is a 422, and the mapping stays exhaustive as new stable codes
/// are added (reflection-driven drift guard).
/// </summary>
public sealed class PipelineRequestProblemMapperTests
{
    private static PipelineRequestValidationError Finding(string code) => new(code, "$.field", "safe");

    /// <summary>The complete, deliberate code → status contract (no code is allowed to drift).</summary>
    private static readonly Dictionary<string, int> ExpectedStatuses = new(StringComparer.Ordinal)
    {
        [PipelineRequestValidationCodes.JsonInvalid] = 400,
        [PipelineRequestValidationCodes.RootInvalid] = 400,
        [PipelineRequestValidationCodes.UnknownField] = 400,
        [PipelineRequestValidationCodes.DuplicateField] = 400,
        [PipelineRequestValidationCodes.FieldTypeInvalid] = 400,
        [PipelineRequestValidationCodes.TooLarge] = 413,
        [PipelineRequestValidationCodes.TooComplex] = 422,
        [PipelineRequestValidationCodes.SiteGeoJsonRequired] = 422,
        [PipelineRequestValidationCodes.SiteGeoJsonInvalid] = 422,
        [PipelineRequestValidationCodes.FeatureCollectionEmpty] = 422,
        [PipelineRequestValidationCodes.FeatureCollectionMultipleUnsupported] = 422,
        [PipelineRequestValidationCodes.SitePropertyMissing] = 422,
        [PipelineRequestValidationCodes.SitePropertyInvalid] = 422,
        [PipelineRequestValidationCodes.UnsupportedGeometryType] = 422,
        [PipelineRequestValidationCodes.UnsupportedCrs] = 422,
        [PipelineRequestValidationCodes.CoordinatesInvalid] = 422,
        [PipelineRequestValidationCodes.CoordinateOutOfRange] = 422,
        [PipelineRequestValidationCodes.RingInvalid] = 422,
        [PipelineRequestValidationCodes.GridResolutionInvalid] = 422,
        [PipelineRequestValidationCodes.AnalysisYearInvalid] = 422,
        [PipelineRequestValidationCodes.AnalysisMonthInvalid] = 422,
        [PipelineRequestValidationCodes.ClipToBoundaryInvalid] = 422,
        [PipelineRequestValidationCodes.ConfidenceOverrideForbidden] = 422,
    };

    [Fact]
    public void EveryDefinedRequestCode_HasTheExpectedStatus()
    {
        foreach (var (code, expectedStatus) in ExpectedStatuses)
        {
            PipelineRequestProblemMapper.MapStatus(code).Should().Be(expectedStatus, "code {0}", code);
        }
    }

    [Fact]
    public void CodeSet_IsExhaustive_NoStableCodeIsUnmapped()
    {
        var definedCodes = typeof(PipelineRequestValidationCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToArray();

        definedCodes.Should().BeEquivalentTo(ExpectedStatuses.Keys,
            "every stable request code must have an explicit HTTP mapping in this test (drift guard)");
    }

    [Fact]
    public void BadRequestCodeSet_IsExactlyTheFiveStructuralCodes()
    {
        PipelineRequestProblemMapper.BadRequestCodes.Should().BeEquivalentTo(
        [
            PipelineRequestValidationCodes.JsonInvalid,
            PipelineRequestValidationCodes.RootInvalid,
            PipelineRequestValidationCodes.UnknownField,
            PipelineRequestValidationCodes.DuplicateField,
            PipelineRequestValidationCodes.FieldTypeInvalid,
        ]);
    }

    [Theory]
    [InlineData(PipelineRequestValidationCodes.JsonInvalid, 400)]
    [InlineData(PipelineRequestValidationCodes.TooLarge, 413)]
    [InlineData(PipelineRequestValidationCodes.TooComplex, 422)]
    [InlineData(PipelineRequestValidationCodes.SitePropertyMissing, 422)]
    public void Map_PrimaryFindingDrivesStatusAndCode(string code, int expectedStatus)
    {
        var problem = PipelineRequestProblemMapper.Map([Finding(code), Finding(PipelineRequestValidationCodes.JsonInvalid)]);

        problem.Status.Should().Be(expectedStatus);
        problem.Code.Should().Be(code, "the first finding is the primary problem");
        problem.Detail.Should().Be("safe");
    }

    [Fact]
    public void Map_EmptyFindings_Throws()
    {
        var act = () => PipelineRequestProblemMapper.Map([]);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Map_SingleTooLargeFinding_Is413()
    {
        var problem = PipelineRequestProblemMapper.Map([Finding(PipelineRequestValidationCodes.TooLarge)]);

        problem.Status.Should().Be(413);
        problem.Code.Should().Be(PipelineRequestValidationCodes.TooLarge);
    }

    [Fact]
    public void RequestTooLarge_SynthesizedFinding_MatchesTheParserShape()
    {
        var finding = PipelineRequestProblemMapper.RequestTooLarge();

        finding.Code.Should().Be(PipelineRequestValidationCodes.TooLarge);
        finding.FieldPath.Should().Be("$");
        finding.Message.Should().Contain(PipelineRequestLimits.MaxRequestBodyBytes.ToString());
    }

    [Fact]
    public void UnknownCode_FallsBackToContractInvalid()
    {
        PipelineRequestProblemMapper.MapStatus("PIPELINE_REQUEST_FUTURE_CODE").Should().Be(422);
    }

    [Fact]
    public void MapStatus_Null_Throws()
    {
        var act = () => PipelineRequestProblemMapper.MapStatus(null!);

        act.Should().Throw<ArgumentNullException>();
    }
}
