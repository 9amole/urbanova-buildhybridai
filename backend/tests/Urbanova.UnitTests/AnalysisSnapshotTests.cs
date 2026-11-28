using FluentAssertions;
using Urbanova.Application.Analysis;
using Urbanova.Domain;
using Urbanova.Infrastructure.Analysis;

namespace Urbanova.UnitTests;

/// <summary>Snapshot-reader edge cases: corrupt input must degrade, never throw or hide problems.</summary>
public sealed class AnalysisSnapshotTests
{
    [Fact]
    public void TryExtractParameters_ValidJson_ReturnsValues()
    {
        AnalysisSnapshot.TryExtractParameters(
            """{"fileId":"abc","parameters":{"vegetationCoverPct":25,"albedo":0.4}}""",
            out var parameters).Should().BeTrue();
        parameters.Should().Contain("vegetationCoverPct", 25).And.Contain("albedo", 0.4);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json")]
    [InlineData("""{"parameters":null}""")]
    [InlineData("""{"other":{}}""")]
    public void TryExtractParameters_MissingOrCorrupt_ReturnsFalseEmpty(string? json)
    {
        AnalysisSnapshot.TryExtractParameters(json, out var parameters).Should().BeFalse();
        parameters.Should().BeEmpty();
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("123")]
    [InlineData("\"just a string\"")]
    public void TryExtractParameters_NonObjectRoot_ReturnsFalseWithoutThrowing(string json)
    {
        var act = () => AnalysisSnapshot.TryExtractParameters(json, out var parameters);
        act.Should().NotThrow();
        AnalysisSnapshot.TryExtractParameters(json, out var parameters).Should().BeFalse();
        parameters.Should().BeEmpty();
    }

    [Fact]
    public void TryExtractParameters_HugeNumber_DoesNotThrow()
    {
        var act = () => AnalysisSnapshot.TryExtractParameters(
            """{"parameters":{"vegetationCoverPct":1e1000}}""", out _);
        act.Should().NotThrow();
    }

    [Fact]
    public void TryExtractParameters_NonNumericValues_Skipped()
    {
        AnalysisSnapshot.TryExtractParameters(
            """{"parameters":{"vegetationCoverPct":25,"note":"x","nested":{}}}""",
            out var parameters).Should().BeTrue();
        parameters.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new KeyValuePair<string, double>("vegetationCoverPct", 25));
    }

    [Fact]
    public void ToAreaValues_UnknownClassification_FallsBackToProblemArea()
    {
        var values = AnalysisSnapshot.ToAreaValues([
            new AreaValueDto(0, 1.0, 31.5, "Moderate"),
            new AreaValueDto(1, 2.0, 40.0, "evil"),
            new AreaValueDto(2, 3.0, 41.0, null!),
            new AreaValueDto(3, 4.0, 28.0, "acceptable"),
        ]);

        values.Should().HaveCount(4);
        values[0].Classification.Should().Be(ProblemClass.Moderate);
        values[1].Classification.Should().Be(ProblemClass.ProblemArea);
        values[2].Classification.Should().Be(ProblemClass.ProblemArea);
        values[3].Classification.Should().Be(ProblemClass.Acceptable);
    }

    [Fact]
    public void ReadAreaValues_UnknownClassification_DoesNotThrow()
    {
        var act = () => AnalysisSnapshot.ReadAreaValues(
            """[{"polygonIndex":0,"area":1.0,"value":40.0,"classification":"evil"}]""");
        act.Should().NotThrow();
        act().Should().ContainSingle().Which.Classification.Should().Be(ProblemClass.ProblemArea);
    }

    [Fact]
    public void ReadParameterMap_ValidJson_ReturnsMap()
    {
        AnalysisSnapshot.ReadParameterMap("""{"vegetationCoverPct":25}""")
            .Should().Contain("vegetationCoverPct", 25);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ReadParameterMap_Missing_ReturnsEmpty(string? json)
    {
        AnalysisSnapshot.ReadParameterMap(json).Should().BeEmpty();
    }

    [Theory]
    [InlineData("""{"parameters":{}}""")]
    [InlineData("""{"analysisType":"HeatAnalysis","parameters":{"vegetationCoverPct":25}}""")]
    public void ReadParametersStrict_ValidObject_ReturnsValid(string json)
    {
        AnalysisSnapshot.ReadParametersStrict(json, out var parameters)
            .Should().Be(AnalysisSnapshot.ParameterReadStatus.Valid);
        if (json.Contains("vegetationCoverPct", StringComparison.Ordinal))
            parameters.Should().Contain("vegetationCoverPct", 25);
        else
            parameters.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("""{"other":{}}""")]
    public void ReadParametersStrict_AbsentSegment_ReturnsMissing(string? json)
    {
        AnalysisSnapshot.ReadParametersStrict(json, out var parameters)
            .Should().Be(AnalysisSnapshot.ParameterReadStatus.Missing);
        parameters.Should().BeEmpty();
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("""{"parameters":null}""")]
    [InlineData("""{"parameters":[]}""")]
    [InlineData("""{"parameters":{"vegetationCoverPct":"high"}}""")]
    [InlineData("""{"parameters":{"vegetationCoverPct":1e1000}}""")]
    public void ReadParametersStrict_CorruptOrInvalid_ReturnsCorrupt(string json)
    {
        var act = () => AnalysisSnapshot.ReadParametersStrict(json, out _);
        act.Should().NotThrow();
        AnalysisSnapshot.ReadParametersStrict(json, out var parameters)
            .Should().Be(AnalysisSnapshot.ParameterReadStatus.Corrupt);
        parameters.Should().BeEmpty();
    }

    [Fact]
    public void ReadAreaValuesStrict_ValidCamelCaseArray_ReturnsValues()
    {
        var status = AnalysisSnapshot.ReadAreaValuesStrict(
            """
            [{"polygonIndex":0,"area":4,"value":36,"classification":"ProblemArea"},
             {"polygonIndex":1,"area":2.5,"value":28,"classification":"acceptable"}]
            """,
            out var values);

        status.Should().Be(AnalysisSnapshot.ResultReadStatus.Valid);
        values.Should().HaveCount(2);
        values[0].Classification.Should().Be(ProblemClass.ProblemArea);
        values[1].Classification.Should().Be(ProblemClass.Acceptable);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ReadAreaValuesStrict_NoPayload_ReturnsMissing(string? json)
    {
        AnalysisSnapshot.ReadAreaValuesStrict(json, out var values)
            .Should().Be(AnalysisSnapshot.ResultReadStatus.Missing);
        values.Should().BeEmpty();
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("[1]")]
    [InlineData("""[{"polygonIndex":0,"area":4,"value":36}]""")]
    [InlineData("""[{"PolygonIndex":0,"area":4,"value":36,"classification":"ProblemArea"}]""")]
    [InlineData("""[{"polygonIndex":0,"area":"4","value":36,"classification":"ProblemArea"}]""")]
    [InlineData("""[{"polygonIndex":0,"area":4,"value":36,"classification":" "}]""")]
    [InlineData("""[{"polygonIndex":0,"area":4,"value":1e1000,"classification":"ProblemArea"}]""")]
    public void ReadAreaValuesStrict_UnusablePayload_ReturnsCorrupt(string json)
    {
        var act = () => AnalysisSnapshot.ReadAreaValuesStrict(json, out _);
        act.Should().NotThrow();
        AnalysisSnapshot.ReadAreaValuesStrict(json, out var values)
            .Should().Be(AnalysisSnapshot.ResultReadStatus.Corrupt);
        values.Should().BeEmpty();
    }
}
