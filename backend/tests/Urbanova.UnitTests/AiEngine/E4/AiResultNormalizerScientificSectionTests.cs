using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Urbanova.Application.AiEngine;
using Urbanova.Application.AiEngine.Contract2;
using Urbanova.Application.AiEngine.Results;
using Urbanova.UnitTests.AiEngine.E3;

namespace Urbanova.UnitTests.AiEngine.E4;

/// <summary>
/// E4 scientific-section integrity: structural invariants only, additive evidence preserved, warnings and limitations
/// preserved in order (including repeats), bounds enforced without rejecting the pinned fixtures, and no scientific
/// value recalculated.
/// </summary>
public sealed class AiResultNormalizerScientificSectionTests
{
    [Fact]
    public void DesignEntryWithWrongJsonKind_IsRejected()
    {
        var bytes = E4TestSupport.MutateFixture(
            E3TestSupport.ResponseSampleSite,
            root => root["result"]!["designs"]![0] = "not-an-object");
        var response = E4TestSupport.Parse(bytes, E3TestSupport.SampleSiteRequestId, E3TestSupport.SampleSiteJob);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidScientificSection);
        exception.FieldPath.Should().Be("result.designs[0]");
    }

    [Fact]
    public void RequiredDesignsSectionMissing_IsRejectedByTheE3StrictParse()
    {
        var bytes = E4TestSupport.MutateFixture(
            E3TestSupport.ResponseSampleSite,
            root => root["result"]!.AsObject().Remove("designs"));

        var exception = Assert.Throws<AiEngineAnalyseException>(
            () => E4TestSupport.Parse(bytes, E3TestSupport.SampleSiteRequestId, E3TestSupport.SampleSiteJob));

        exception.Kind.Should().Be(AiEngineAnalyseFailureKind.MalformedResponse);
    }

    [Fact]
    public void DesignMetricsWrongJsonKind_IsRejected()
    {
        var response = E4TestSupport.Response(
            designs: [E4TestSupport.Design(metrics: """{"not":"an array"}""")]);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidScientificSection);
        exception.FieldPath.Should().Be("result.designs[0].metrics");
    }

    [Fact]
    public void AdditiveFieldsInsideScientificSections_ArePreserved()
    {
        var bytes = E4TestSupport.MutateFixture(
            E3TestSupport.ResponseSampleSite,
            root =>
            {
                root["result"]!["designs"]![0]!["metrics"]![0]!["future_metric_field"] = "kept";
                root["result"]!["datasets"]![0]!["future_dataset_field"] = new JsonObject { ["x"] = 1 };
                root["result"]!["provider_requests"]![0]!["future_provider_field"] = true;
            });
        var response = E4TestSupport.Parse(bytes, E3TestSupport.SampleSiteRequestId, E3TestSupport.SampleSiteJob);

        var normalized = AiResultNormalizer.Normalize(response, E4TestSupport.Context());

        normalized.Designs[0].GetProperty("metrics")[0].GetProperty("future_metric_field").GetString().Should().Be("kept");
        normalized.Datasets[0].GetProperty("future_dataset_field").GetProperty("x").GetInt32().Should().Be(1);
        normalized.ProviderRequests[0].GetProperty("future_provider_field").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public void WarningsAndLimitations_KeepOrderAndRepeatedEntries()
    {
        var response = E4TestSupport.Response(
            warnings: ["second", "first", "second"],
            limitations: ["limitation-b", "limitation-a", "limitation-a"]);

        var normalized = AiResultNormalizer.Normalize(response, E4TestSupport.Context());

        normalized.Warnings.Should().Equal("second", "first", "second");
        normalized.Limitations.Should().Equal("limitation-b", "limitation-a", "limitation-a");
    }

    [Fact]
    public void EmptyWarningsAndLimitations_AreValid()
    {
        var normalized = E4TestSupport.NormalizeSampleSite();

        normalized.Warnings.Should().BeEmpty();
        normalized.Limitations.Should().HaveCount(5);
    }

    [Fact]
    public void NullWarningEntry_IsRejected()
    {
        var response = E4TestSupport.Response(warnings: ["valid", null!]);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidScientificSection);
        exception.FieldPath.Should().Be("result.warnings");
    }

    [Fact]
    public void DesignsBeyondTheUpstreamMaximum_AreRejectedAtTheSafetyBound()
    {
        var designs = Enumerable.Range(0, AiContract2.MaxDesigns + 1)
            .Select(index => E4TestSupport.Design("succeeded", id: $"design-{index}", kind: "alternative", name: $"Design {index}"))
            .ToList();
        var response = E4TestSupport.Response(designs: designs);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.SafetyLimitExceeded);
        exception.FieldPath.Should().Be("result.designs");
    }

    [Fact]
    public void ObjectivesBeyondTheClosedUpstreamSet_AreRejectedAtTheSafetyBound()
    {
        var objectives = string.Join(',', Enumerable.Range(0, AiContract2.MaxObjectives + 1).Select(_ => """{"objective":"main_concerns"}"""));
        var response = E4TestSupport.Response(
            designs: [E4TestSupport.Design(objectives: $"[{objectives}]")]);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.SafetyLimitExceeded);
        exception.FieldPath.Should().Be("result.designs[0].objectives");
    }

    [Fact]
    public void DatasetMissingRequiredMember_IsRejected()
    {
        var dataset = E4TestSupport.Json("""
            {"id":"dst_1","dataset_type":"weather_daily","data_nature":null,"approval_status":null,
             "approval_label":"Approved","terms_confirmed":true,"license":null,"attribution":null}
            """);
        var response = E4TestSupport.Response(datasets: [dataset]);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidScientificSection);
        exception.FieldPath.Should().Be("result.datasets[0].source_id");
    }

    [Fact]
    public void DuplicateDatasetId_IsRejected()
    {
        var response = E4TestSupport.Response(
            datasets: [E4TestSupport.Dataset("dst_1"), E4TestSupport.Dataset("dst_1", "osm_overpass")]);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidScientificSection);
        exception.FieldPath.Should().Be("result.datasets[1].id");
    }

    [Fact]
    public void ProviderRequestWithWrongFieldKind_IsRejected()
    {
        var response = E4TestSupport.Response(
            providerRequests: [E4TestSupport.Json("""{"provider":5}""")]);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidScientificSection);
        exception.FieldPath.Should().Be("result.provider_requests[0].provider");
    }

    [Fact]
    public void ProviderRequestNegativeDuration_IsRejected()
    {
        var response = E4TestSupport.Response(
            providerRequests: [E4TestSupport.Json("""{"provider":"p","duration_ms":-1}""")]);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidScientificSection);
        exception.FieldPath.Should().Be("result.provider_requests[0].duration_ms");
    }

    [Fact]
    public void ComparisonWithWrongJsonKind_IsRejected()
    {
        var response = E4TestSupport.Response(comparison: E4TestSupport.Json("[1,2,3]"));

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidScientificSection);
        exception.FieldPath.Should().Be("result.comparison");
    }

    [Fact]
    public void ComparisonIsPreservedWithoutInventingAWinnerOrRecalculating()
    {
        using var fixture = JsonDocument.Parse(E3TestSupport.ReadFixtureBytes(E3TestSupport.ResponseSampleSite));
        var sourceComparison = fixture.RootElement.GetProperty("result").GetProperty("comparison");

        var normalized = E4TestSupport.NormalizeSampleSite();

        JsonElement.DeepEquals(normalized.Comparison!.Value, sourceComparison).Should().BeTrue();
        normalized.Comparison.Value.GetProperty("choice").GetProperty("best").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public void ScientificValuesAreNotRoundedOrReclassified()
    {
        using var fixture = JsonDocument.Parse(E3TestSupport.ReadFixtureBytes(E3TestSupport.ResponseSampleSite));
        var sourceMetric = fixture.RootElement.GetProperty("result").GetProperty("designs")[0].GetProperty("metrics")[0];

        var normalized = E4TestSupport.NormalizeSampleSite();
        var normalizedMetric = normalized.Designs[0].GetProperty("metrics")[0];

        JsonElement.DeepEquals(normalizedMetric, sourceMetric).Should().BeTrue();
        normalizedMetric.GetProperty("value").GetDouble().Should().Be(sourceMetric.GetProperty("value").GetDouble());
        normalizedMetric.GetProperty("condition").GetString().Should().Be(sourceMetric.GetProperty("condition").GetString());
    }

    [Fact]
    public void SiteOnlyDesignWithNullIdentity_IsAccepted()
    {
        var response = E4TestSupport.Response(
            designs: [E4TestSupport.Design("succeeded", id: null, kind: null, name: null, analysisMode: "site")]);

        var normalized = AiResultNormalizer.Normalize(response, E4TestSupport.Context());

        normalized.Designs[0].GetProperty("design_id").ValueKind.Should().Be(JsonValueKind.Null);
        normalized.DesignStatuses.Should().Equal(AiNormalizedResultStatus.Succeeded);
    }

    [Fact]
    public void DesignWithKindButNullIdentity_IsRejected()
    {
        var response = E4TestSupport.Response(
            designs: [E4TestSupport.Design("succeeded", id: null, kind: "baseline", name: null)]);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidScientificSection);
    }

    [Fact]
    public void DuplicateDesignId_IsRejected()
    {
        var response = E4TestSupport.Response(
            AiContractAnalysisStatus.PartiallySucceeded,
            designs:
            [
                E4TestSupport.Design("succeeded", id: "same", kind: "baseline"),
                E4TestSupport.Design("partially_succeeded", id: "same", kind: "alternative", name: "Alternative"),
            ]);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidScientificSection);
        exception.FieldPath.Should().Be("result.designs[1].design_id");
    }

    [Fact]
    public void MoreThanOneBaseline_IsRejected()
    {
        var response = E4TestSupport.Response(
            AiContractAnalysisStatus.PartiallySucceeded,
            designs:
            [
                E4TestSupport.Design("succeeded", id: "b1", kind: "baseline"),
                E4TestSupport.Design("partially_succeeded", id: "b2", kind: "baseline", name: "Second baseline"),
            ]);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidScientificSection);
        exception.FieldPath.Should().Be("result.designs[1].kind");
    }

    [Fact]
    public void DesignWarningsMustBeStrings()
    {
        var response = E4TestSupport.Response(
            designs: [E4TestSupport.Design(warnings: "[1]")]);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidScientificSection);
        exception.FieldPath.Should().Be("result.designs[0].warnings");
    }
}
