using FluentAssertions;
using Urbanova.Application.PipelineIntegration;
using Urbanova.Infrastructure.Pipeline;

namespace Urbanova.UnitTests;

/// <summary>
/// Contract tests for the semantic validator. Rules are exactly the contract-supported ones
/// (see <see cref="PipelineResponseValidator"/> documentation); pending AI/Data clarifications
/// (threshold inclusivity at 0.35 / 0.60, priority-band derivation, zone_id format, geometry
/// mapping, delta formulas) are deliberately NOT implemented and the tests pin that down.
/// All payloads come from the SYNTHETIC fixtures in Fixtures/Pipeline (see the README there).
/// </summary>
public sealed class PipelineResponseValidatorTests
{
    private static readonly PipelineResponseValidator Validator = new();

    private static PipelineValidationResult ValidateVariant(string fixtureFile)
        => Validator.Validate(PipelineResponseJson.Deserialize(PipelineFixtures.ReadRaw(fixtureFile)));

    private static PipelineValidationResult ValidateMutated(Action<System.Text.Json.Nodes.JsonObject> mutation)
        => Validator.Validate(PipelineFixtures.BuildHighVariant(mutation));

    [Fact]
    public void ValidHighFixture_PassesValidation()
    {
        ValidateVariant(PipelineFixtures.ValidHigh).Errors.Should().BeEmpty();
    }

    [Fact]
    public void ValidLowFixture_PassesValidation_LowConfidenceIsDocumentedAndValid()
    {
        var response = PipelineResponseJson.Deserialize(PipelineFixtures.ReadRaw(PipelineFixtures.ValidLow));

        Validator.Validate(response).Errors.Should().BeEmpty();
        response.Schema!.DataConfidence.Should().Be(
            DataConfidence.Low,
            "LOW is a documented value; confidence is never re-derived from coverage in this repository");
    }

    [Fact]
    public void BoundaryScoresFixture_PassesValidation_AndIsNotReclassified()
    {
        var response = PipelineResponseJson.Deserialize(PipelineFixtures.ReadRaw(PipelineFixtures.BoundaryScores));

        Validator.Validate(response).Errors.Should().BeEmpty();

        var zones = response.ThermalRisk!.ZoneScores!;
        var moderateBoundary = zones.Single(z => z.ZoneId == "Z-03");
        var acceptableBoundary = zones.Single(z => z.ZoneId == "Z-05");

        moderateBoundary.TriScore.Should().Be(0.60);
        moderateBoundary.ConditionClass.Should().Be(
            ConditionClass.Moderate,
            "inclusive/exclusive semantics at 0.60 are pending AI/Data; the backend never reclassifies or rejects boundary values");
        acceptableBoundary.TriScore.Should().Be(0.35);
        acceptableBoundary.ConditionClass.Should().Be(ConditionClass.Acceptable);

        var thresholds = response.ThermalRisk.Classification!.Thresholds!;
        thresholds.Moderate!.Min.Should().Be(0.35);
        thresholds.Problem!.Min.Should().Be(0.60);
    }

    [Fact]
    public void MissingSection_Fails_WithSectionMissingCode()
    {
        var error = ValidateVariant(PipelineFixtures.MissingSection).Errors.Should().ContainSingle().Which;

        error.Code.Should().Be(PipelineValidationCodes.SectionMissing);
        error.FieldPath.Should().Be("expected_impact");
    }

    [Fact]
    public void UnsupportedSchemaVersion_Fails()
    {
        var error = ValidateVariant(PipelineFixtures.UnsupportedSchemaVersion).Errors.Should().ContainSingle().Which;

        error.Code.Should().Be(PipelineValidationCodes.SchemaVersionUnsupported);
        error.FieldPath.Should().Be("_schema.version");
    }

    [Fact]
    public void DuplicateZoneId_Fails_AndOrphanedReferencesFailToo()
    {
        var errors = ValidateMutated(root =>
            root["thermal_risk"]!["zone_scores"]![5]!["zone_id"] = "Z-01").Errors;

        errors.Select(e => (e.Code, e.FieldPath)).Should().BeEquivalentTo(new[]
        {
            (PipelineValidationCodes.DuplicateValue, "thermal_risk.zone_scores[5].zone_id"),
            (PipelineValidationCodes.UnknownReference, "cause_attribution.factor_details[5].top_zones[0].zone_id"),
        });
    }

    [Fact]
    public void UnresolvableZoneReference_Fails()
    {
        var error = ValidateVariant(PipelineFixtures.InvalidZoneReference).Errors.Should().ContainSingle().Which;

        error.Code.Should().Be(PipelineValidationCodes.UnknownReference);
        error.FieldPath.Should().Be("recommendations.zone_recommendations[0].zone_id");
    }

    [Fact]
    public void BlankZoneId_Fails_WithRequiredFieldCode_AtTheExactZonePath()
    {
        var errors = ValidateMutated(root =>
            root["thermal_risk"]!["zone_scores"]![0]!["zone_id"] = "").Errors;

        // No zone_id format rule is invented here: blank is rejected as a missing required
        // value at its exact logical path (the example Z-123 shape is never enforced). The
        // blank identity also orphans downstream references to Z-01, which the unknown-
        // reference rule reports separately.
        errors.Should().Contain(e =>
            e.Code == PipelineValidationCodes.FieldRequired
            && e.FieldPath == "thermal_risk.zone_scores[0].zone_id");
    }

    [Fact]
    public void UnknownHotspotClusterZoneReference_Fails_WithUnknownReferenceCode()
    {
        var error = ValidateMutated(root =>
            root["problem_areas"]!["hotspot_clusters"]![0]!["zone_ids"]![0] = "Z-99")
            .Errors.Should().ContainSingle().Which;

        error.Code.Should().Be(PipelineValidationCodes.UnknownReference);
        error.FieldPath.Should().Be("problem_areas.hotspot_clusters[0].zone_ids[0]");
    }

    [Fact]
    public void ClassificationCountTotalMismatch_Fails()
    {
        var error = ValidateVariant(PipelineFixtures.InvalidClassificationTotal).Errors.Should().ContainSingle().Which;

        error.Code.Should().Be(PipelineValidationCodes.TotalMismatch);
        error.FieldPath.Should().Be("thermal_risk.classification.counts");
    }

    [Fact]
    public void TriScoreOutOfRange_Fails()
    {
        var error = ValidateMutated(root =>
            root["thermal_risk"]!["zone_scores"]![0]!["tri_score"] = 1.4).Errors.Should().ContainSingle().Which;

        error.Code.Should().Be(PipelineValidationCodes.ValueOutOfRange);
        error.FieldPath.Should().Be("thermal_risk.zone_scores[0].tri_score");
    }

    [Fact]
    public void ClassPercentagesNotSummingTo100_Fails()
    {
        var error = ValidateMutated(root =>
            root["thermal_risk"]!["classification"]!["percentages"]!["problem"] = 43.4).Errors.Should().ContainSingle().Which;

        error.Code.Should().Be(PipelineValidationCodes.PercentageMismatch);
        error.FieldPath.Should().Be("thermal_risk.classification.percentages");
    }

    [Fact]
    public void CostByPriorityTotalMismatch_Fails()
    {
        var error = ValidateMutated(root =>
            root["cost_estimate"]!["by_priority"]!["planned_egp"] = 3000.0).Errors.Should().ContainSingle().Which;

        error.Code.Should().Be(PipelineValidationCodes.TotalMismatch);
        error.FieldPath.Should().Be("cost_estimate.by_priority");
    }

    [Fact]
    public void CostByInterventionTotalsNotReconcilingWithTotalCost_Fails()
    {
        // The row product (cost_egp_m2 x total_area_m2) stays internally consistent, so the
        // only failure is the row-sum reconciliation against total_cost_egp: 12,000 vs 15,000
        // is far outside the documented 1 EGP monetary tolerance.
        var error = ValidateMutated(root =>
        {
            root["cost_estimate"]!["by_intervention"]![0]!["total_egp"] = 5000.0;
            root["cost_estimate"]!["by_intervention"]![0]!["total_area_m2"] = 50.0;
        }).Errors.Should().ContainSingle().Which;

        error.Code.Should().Be(PipelineValidationCodes.TotalMismatch);
        error.FieldPath.Should().Be("cost_estimate.by_intervention");
    }

    [Fact]
    public void DuplicateClimateScenarioHorizonPair_Fails_WithDuplicateValueCode()
    {
        // Row 1 becomes the same (scenario, horizon_year) pair as row 0. The row count stays
        // four: only the duplicate pair is rejected.
        var error = ValidateMutated(root =>
            root["future_predictions"]!["climate_scenarios"]![1]!["horizon_year"] = 2050)
            .Errors.Should().ContainSingle().Which;

        error.Code.Should().Be(PipelineValidationCodes.DuplicateValue);
        error.FieldPath.Should().Be("future_predictions.climate_scenarios[1]");
    }

    [Fact]
    public void ProjectedHotspotZonesExceedingTotalZones_Fails_WithRangeCode()
    {
        // site_profile.site_metrics.total_zones is 6; a projected estimate of 7 is impossible.
        // No climate formula is applied: only the documented upper bound is checked.
        var error = ValidateMutated(root =>
            root["future_predictions"]!["climate_scenarios"]![0]!["projected_hotspot_zones_estimate"] = 7)
            .Errors.Should().ContainSingle().Which;

        error.Code.Should().Be(PipelineValidationCodes.ValueOutOfRange);
        error.FieldPath.Should().Be("future_predictions.climate_scenarios[0].projected_hotspot_zones_estimate");
    }

    [Fact]
    public void RoiRatioMissingDenominator_Fails()
    {
        var error = ValidateMutated(root =>
            root["cost_estimate"]!["roi_metrics"]!["tri_points_reduced"] = null).Errors.Should().ContainSingle().Which;

        error.Code.Should().Be(PipelineValidationCodes.RatioInvalid);
        error.FieldPath.Should().Be("cost_estimate.roi_metrics.cost_per_tri_point_egp");
    }

    [Fact]
    public void ZeroZonesWithInterventions_FailsForBreakdownAndRoiDenominator()
    {
        var errors = ValidateMutated(root =>
            root["recommendations"]!["zones_with_interventions"] = 0).Errors;

        errors.Select(e => (e.Code, e.FieldPath)).Should().BeEquivalentTo(new[]
        {
            (PipelineValidationCodes.TotalMismatch, "recommendations.priority_breakdown"),
            (PipelineValidationCodes.RatioInvalid, "cost_estimate.roi_metrics.cost_per_zone_treated_egp"),
        });
    }

    [Fact]
    public void DuplicateInterventionRankWithinZone_Fails()
    {
        var error = ValidateMutated(root =>
            root["recommendations"]!["zone_recommendations"]![0]!["interventions"]![1]!["rank"] = 1)
            .Errors.Should().ContainSingle().Which;

        error.Code.Should().Be(PipelineValidationCodes.DuplicateValue);
        error.FieldPath.Should().Be("recommendations.zone_recommendations[0].interventions[1].rank");
    }

    [Fact]
    public void MissingRequiredZoneField_Fails_InsteadOfDefaulting()
    {
        var error = ValidateMutated(root =>
            root["thermal_risk"]!["zone_scores"]![1]!.AsObject().Remove("tri_score"))
            .Errors.Should().ContainSingle().Which;

        error.Code.Should().Be(PipelineValidationCodes.FieldRequired);
        error.FieldPath.Should().Be("thermal_risk.zone_scores[1].tri_score");
    }

    [Fact]
    public void FormulaWeightsDivergingFromSchemaWeights_Fail()
    {
        var error = ValidateMutated(root =>
        {
            root["thermal_risk"]!["formula"]!["weights"]!["LST"] = 0.10;
            root["thermal_risk"]!["formula"]!["weights"]!["BCR"] = 0.25;
        }).Errors.Should().ContainSingle().Which;

        error.Code.Should().Be(PipelineValidationCodes.TotalMismatch);
        error.FieldPath.Should().Be("thermal_risk.formula.weights");
    }

    [Fact]
    public void MultipleDefects_AreAllReported_NotJustTheFirst()
    {
        var errors = ValidateMutated(root =>
        {
            root["thermal_risk"]!["zone_scores"]![5]!["zone_id"] = "Z-01";
            root["recommendations"]!["zone_recommendations"]![0]!["zone_id"] = "Z-99";
            root["thermal_risk"]!["classification"]!["counts"]!["problem"] = 3;
        }).Errors;

        errors.Select(e => (e.Code, e.FieldPath)).Should().BeEquivalentTo(new[]
        {
            (PipelineValidationCodes.DuplicateValue, "thermal_risk.zone_scores[5].zone_id"),
            (PipelineValidationCodes.UnknownReference, "cause_attribution.factor_details[5].top_zones[0].zone_id"),
            (PipelineValidationCodes.UnknownReference, "recommendations.zone_recommendations[0].zone_id"),
            (PipelineValidationCodes.TotalMismatch, "thermal_risk.classification.counts"),
        });
    }

    [Fact]
    public void NullResponse_Fails_WithRootLevelError()
    {
        var error = Validator.Validate(null).Errors.Should().ContainSingle().Which;

        error.Code.Should().Be(PipelineValidationCodes.FieldRequired);
        error.FieldPath.Should().Be("$");
    }

    [Fact]
    public void ZoneIdentity_UsesZoneIdOnly_AndNeverRequiresGeometry()
    {
        var propertyNames = typeof(ZoneScore).GetProperties().Select(p => p.Name).ToArray();

        propertyNames.Should().Contain(nameof(ZoneScore.ZoneId));
        propertyNames.Should().NotContain(name => name.Contains("Polygon", StringComparison.OrdinalIgnoreCase));
        propertyNames.Should().NotContain(name => name.Contains("Geometry", StringComparison.OrdinalIgnoreCase));

        ValidateVariant(PipelineFixtures.ValidHigh).Errors.Should().BeEmpty(
            "zones carry no geometry in the contract and must validate through zone_id identity alone; no PolygonIndex is ever inferred");
    }

    [Fact]
    public void Tolerances_AreCentralizedNamedConstants()
    {
        PipelineValidationTolerances.PercentageTotal.Should().Be(1.0);
        PipelineValidationTolerances.MonetaryAbsoluteEgp.Should().Be(1.0);
        PipelineValidationTolerances.MonetaryDerivedRelative.Should().Be(0.001);
        PipelineValidationTolerances.AreaConversionHa.Should().Be(0.01);
        PipelineValidationTolerances.TriValue.Should().Be(1e-6);
        PipelineValidationTolerances.WeightTotal.Should().Be(0.01);
    }
}
