using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using Urbanova.Application.PipelineIntegration;
using Urbanova.Infrastructure.Pipeline;

namespace Urbanova.UnitTests;

/// <summary>
/// Contract tests for the pipeline response JSON mapping layer (schema 2.0): exact snake_case
/// names, strict numbers, string-only enums and the forward-compatibility policy. All payloads
/// come from the SYNTHETIC fixtures in Fixtures/Pipeline (see the README in that folder); they
/// are not real pipeline output.
/// </summary>
public sealed class PipelineResponseDeserializationTests
{
    [Fact]
    public void ValidFixture_Deserializes_WithSchemaAndAllNineSections()
    {
        var response = PipelineResponseJson.Deserialize(PipelineFixtures.ReadRaw(PipelineFixtures.ValidHigh));

        object?[] sections =
        [
            response.Schema,
            response.SiteProfile,
            response.AnalysisResults,
            response.ThermalRisk,
            response.ProblemAreas,
            response.CauseAttribution,
            response.Recommendations,
            response.ExpectedImpact,
            response.CostEstimate,
            response.FuturePredictions,
        ];

        sections.Should().HaveCount(10, "the contract is _schema plus nine domain objects");
        sections.Should().NotContainNulls();
    }

    [Fact]
    public void ValidFixture_MapsExactSnakeCaseNames_AndDocumentedTypes()
    {
        var response = PipelineResponseJson.Deserialize(PipelineFixtures.ReadRaw(PipelineFixtures.ValidHigh));

        response.Schema!.Version.Should().Be("2.0");
        response.Schema.DataConfidence.Should().Be(DataConfidence.High);
        response.Schema.GeneratedAt.Should().Be(new DateTimeOffset(2026, 10, 15, 16, 0, 0, TimeSpan.Zero));
        response.Schema.TriActiveWeights!.Lst.Should().Be(0.30);

        response.SiteProfile!.SiteId.Should().Be("SITE-SYNTH-001");
        response.SiteProfile.Location!.CentroidLon.Should().Be(31.301);
        response.SiteProfile.SiteMetrics!.TotalZones.Should().Be(6);

        response.AnalysisResults!.Variables.Should().ContainKey("LST_C");
        response.AnalysisResults.Variables!["LST_C"].Unit.Should().Be("degC");

        response.ThermalRisk!.ZoneScores.Should().HaveCount(6);
        response.ThermalRisk.ZoneScores![0].ZoneId.Should().Be("Z-01");
        response.ThermalRisk.ZoneScores[0].ConditionClass.Should().Be(ConditionClass.Problem);
        response.ThermalRisk.ZoneScores[0].DominantCause.Should().Be(DominantCause.Lst);
        response.ThermalRisk.ZoneScores[0].TriPercentile.Should().Be(95.0);

        response.ProblemAreas!.HotspotClusters![0].ClusterId.Should().Be(1, "cluster_id is an int in the contract");

        response.Recommendations!.ZoneRecommendations![0].Interventions![0].Id.Should().Be("INT-01");
        response.Recommendations.ZoneRecommendations[0].InterventionPriority.Should().Be(InterventionPriority.Immediate);

        response.ExpectedImpact!.Aggregate!.MeanDeltaTriAbs.Should().Be(-0.135);
        response.CostEstimate!.Currency.Should().Be("EGP");
        response.CostEstimate.PriceYear.Should().Be(2026);
        response.CostEstimate.TotalCostEgp.Should().Be(15000.0m);

        response.FuturePredictions!.ClimateScenarios.Should().HaveCount(4);
        response.FuturePredictions.ClimateScenarios![0].HorizonYear.Should().Be(2050);
        response.FuturePredictions.SeasonalContext!.SummerPeak!.Months.Should().Be("June\u2013September");
    }

    [Fact]
    public void MissingKnownJsonProperty_BecomesNull_NotDefault()
    {
        var response = PipelineFixtures.BuildHighVariant(root =>
            root["thermal_risk"]!["zone_scores"]![0]!.AsObject().Remove("tri_score"));

        response.ThermalRisk!.ZoneScores![0].TriScore.Should().BeNull(
            "missing contract data must never be converted into a zero/default value");
    }

    [Fact]
    public void CamelCaseKnownName_IsNotMapped_AndBecomesAnAdditiveMember()
    {
        var response = PipelineFixtures.BuildHighVariant(root =>
        {
            var zone = root["thermal_risk"]!["zone_scores"]![0]!.AsObject();
            zone.Remove("tri_score");
            zone["triScore"] = 0.82;
        });

        response.ThermalRisk!.ZoneScores![0].TriScore.Should().BeNull(
            "property names are matched exactly (case-sensitive snake_case)");
        response.ThermalRisk.ZoneScores[0].AdditionalFields.Should().ContainKey("triScore");
    }

    [Fact]
    public void UnknownAdditiveMembers_AreCaptured_AndDoNotAffectKnownFields()
    {
        var response = PipelineResponseJson.Deserialize(
            PipelineFixtures.ReadRaw(PipelineFixtures.UnknownAdditiveFields));

        response.AdditionalFields.Should().ContainKey("model_metadata");
        response.ThermalRisk!.AdditionalFields.Should().ContainKey("extra_diagnostics");
        response.AnalysisResults!.Variables!["LST_C"].AdditionalFields.Should().ContainKey("extra_flag");

        response.SiteProfile!.SiteId.Should().Be("SITE-SYNTH-001");
        response.ThermalRisk.ZoneScores.Should().HaveCount(6);
    }

    [Fact]
    public void UnknownEnumName_FailsSafely_WithJsonInvalidCode()
    {
        var json = PipelineFixtures.BuildHighVariantJson(root =>
            root["thermal_risk"]!["zone_scores"]![0]!["condition_class"] = "extremely-hot");

        var succeeded = PipelineResponseJson.TryDeserialize(json, out var response, out var error);

        succeeded.Should().BeFalse();
        response.Should().BeNull();
        error!.Code.Should().Be(PipelineValidationCodes.JsonInvalid);
        error.FieldPath.Should().Contain("condition_class");
    }

    [Fact]
    public void NumericEnumValue_FailsSafely()
    {
        var json = PipelineFixtures.BuildHighVariantJson(root =>
            root["thermal_risk"]!["zone_scores"]![0]!["condition_class"] = 2);

        var succeeded = PipelineResponseJson.TryDeserialize(json, out _, out var error);

        succeeded.Should().BeFalse("numeric enum values are rejected; enums convert explicitly by documented name only");
        error!.Code.Should().Be(PipelineValidationCodes.JsonInvalid);
    }

    [Fact]
    public void StringEncodedNumber_Fails_StrictNumberHandling()
    {
        var json = PipelineFixtures.BuildHighVariantJson(root =>
            root["thermal_risk"]!["zone_scores"]![0]!["tri_score"] = "0.82");

        var succeeded = PipelineResponseJson.TryDeserialize(json, out _, out var error);

        succeeded.Should().BeFalse();
        error!.Code.Should().Be(PipelineValidationCodes.JsonInvalid);
        error.FieldPath.Should().Contain("tri_score");
    }

    [Fact]
    public void JsoncComments_AreRejected_StrictJsonOnly()
    {
        const string json = "{ // synthetic comment\n \"_schema\": { \"version\": \"2.0\" } }";

        var succeeded = PipelineResponseJson.TryDeserialize(json, out _, out var error);

        succeeded.Should().BeFalse();
        error!.Code.Should().Be(PipelineValidationCodes.JsonInvalid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("null")]
    [InlineData("{ \"_schema\": ")]
    public void EmptyNullOrMalformedPayload_FailsSafely(string json)
    {
        var succeeded = PipelineResponseJson.TryDeserialize(json, out var response, out var error);

        succeeded.Should().BeFalse();
        response.Should().BeNull();
        error!.Code.Should().Be(PipelineValidationCodes.JsonInvalid);
        error.FieldPath.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void SerializerPolicy_IsStrict_AndCaseSensitive()
    {
        PipelineResponseJson.Options.PropertyNameCaseInsensitive.Should().BeFalse();
        PipelineResponseJson.Options.NumberHandling.Should().Be(JsonNumberHandling.Strict);
        PipelineResponseJson.Options.AllowTrailingCommas.Should().BeFalse();
        PipelineResponseJson.Options.ReadCommentHandling.Should().Be(JsonCommentHandling.Disallow);
        PipelineResponseJson.Options.Converters.OfType<JsonStringEnumConverter>().Should().ContainSingle();
    }
}
