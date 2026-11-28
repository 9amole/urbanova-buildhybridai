namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Strict semantic validation of the approved pipeline response contract
/// (schema version 2.0 / pipeline version 4.0). Every rule below is taken from
/// backend/docs/BACKEND_API_SPEC.md; nothing is recomputed, reclassified, reordered or
/// defaulted here.
/// <para>
/// Explicitly NOT implemented (pending AI/Data clarification, documented in
/// backend/docs/pipeline-integration-status.md):
/// threshold inclusivity at 0.35 / 0.60, priority-band derivation, zone_id format rules,
/// generated-zone geometry mapping, tri_percentile definition, UTCI derivation, full
/// disclaimer texts, "expected exactly four climate scenario rows", delta-formula
/// reconciliation of mean_delta_tri_abs, and the full intervention catalog.
/// </para>
/// <para>
/// Forward compatibility: unknown additive members are captured by deserialization
/// (JsonExtensionData) and never influence these checks. Failure handling (future): an
/// invalid response fails the analysis job, creates no projections and surfaces only safe
/// internal errors; raw-payload retention policy is a later PR.
/// </para>
/// </summary>
public sealed class PipelineResponseValidator : IPipelineResponseValidator
{
    /// <summary>Schema versions this validator understands (contract <c>_schema.version</c>).</summary>
    public static readonly IReadOnlyList<string> SupportedSchemaVersions = ["2.0"];

    public PipelineValidationResult Validate(PipelineAnalysisResponse? response)
    {
        if (response is null)
        {
            return new PipelineValidationResult(
            [
                new(PipelineValidationCodes.FieldRequired, "$", "A pipeline response object is required."),
            ]);
        }

        var errors = new List<PipelineValidationError>();

        ValidateSchema(response.Schema, errors);
        ValidateSiteProfile(response.SiteProfile, errors);
        ValidateAnalysisResults(response.AnalysisResults, errors);
        var zones = ValidateThermalRisk(
            response.ThermalRisk,
            response.Schema,
            response.SiteProfile?.SiteMetrics?.TotalZones,
            errors);
        ValidateProblemAreas(response.ProblemAreas, zones, errors);
        ValidateCauseAttribution(response.CauseAttribution, zones, errors);
        ValidateRecommendations(response.Recommendations, zones, errors);
        ValidateExpectedImpact(response.ExpectedImpact, zones, errors);
        ValidateCostEstimate(
            response.CostEstimate,
            response.Recommendations?.ZonesWithInterventions,
            errors);
        ValidateFuturePredictions(response.FuturePredictions, zones, errors);

        return new PipelineValidationResult(errors);
    }

    /// <summary>Identity context shared by the sections that reference zone/cluster identities.</summary>
    private sealed record ZoneContext(IReadOnlySet<string>? KnownZoneIds, int? TotalZones);

    // ---------------------------------------------------------------- _schema

    private static void ValidateSchema(PipelineSchemaInformation? schema, List<PipelineValidationError> errors)
    {
        if (schema is null)
        {
            AddSectionMissing(errors, "_schema");
            return;
        }

        if (string.IsNullOrWhiteSpace(schema.Version))
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "_schema.version", "Required field is missing or empty."));
        }
        else if (!SupportedSchemaVersions.Contains(schema.Version, StringComparer.Ordinal))
        {
            errors.Add(new(
                PipelineValidationCodes.SchemaVersionUnsupported,
                "_schema.version",
                $"Schema version '{schema.Version}' is not supported by this backend (supported: {string.Join(", ", SupportedSchemaVersions)})."));
        }

        RequireText(schema.Generator, "_schema.generator", errors);

        if (schema.GeneratedAt is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "_schema.generated_at", "Required field is missing."));
        }
        else if (schema.GeneratedAt.Value.Offset != TimeSpan.Zero)
        {
            errors.Add(new(PipelineValidationCodes.FieldInvalid, "_schema.generated_at", "Timestamp must be in UTC (offset +00:00)."));
        }

        RequirePresent(schema.DataConfidence, "_schema.data_confidence", errors);
        ValidateWeights(schema.TriActiveWeights, "_schema.tri_active_weights", errors);
    }

    private static void ValidateWeights(TriFactorWeights? weights, string path, List<PipelineValidationError> errors)
    {
        if (weights is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, path, "Required object is missing."));
            return;
        }

        RequirePresent(weights.Lst, $"{path}.LST", errors);
        RequirePresent(weights.Ndvi, $"{path}.NDVI", errors);
        RequirePresent(weights.Isf, $"{path}.ISF", errors);
        RequirePresent(weights.Svf, $"{path}.SVF", errors);
        RequirePresent(weights.Solar, $"{path}.Solar", errors);
        RequirePresent(weights.Bcr, $"{path}.BCR", errors);

        CheckRange(weights.Lst, 0.0, 1.0, $"{path}.LST", errors, PipelineValidationTolerances.TriValue);
        CheckRange(weights.Ndvi, 0.0, 1.0, $"{path}.NDVI", errors, PipelineValidationTolerances.TriValue);
        CheckRange(weights.Isf, 0.0, 1.0, $"{path}.ISF", errors, PipelineValidationTolerances.TriValue);
        CheckRange(weights.Svf, 0.0, 1.0, $"{path}.SVF", errors, PipelineValidationTolerances.TriValue);
        CheckRange(weights.Solar, 0.0, 1.0, $"{path}.Solar", errors, PipelineValidationTolerances.TriValue);
        CheckRange(weights.Bcr, 0.0, 1.0, $"{path}.BCR", errors, PipelineValidationTolerances.TriValue);

        if (TrySumDoubles([weights.Lst, weights.Ndvi, weights.Isf, weights.Svf, weights.Solar, weights.Bcr], out var sum)
            && Math.Abs(sum - 1.0) > PipelineValidationTolerances.WeightTotal)
        {
            errors.Add(new(PipelineValidationCodes.TotalMismatch, path, "TRI weights must sum to approximately 1.0."));
        }
    }

    // ---------------------------------------------------------- site_profile

    private static void ValidateSiteProfile(SiteProfileSection? section, List<PipelineValidationError> errors)
    {
        if (section is null)
        {
            AddSectionMissing(errors, "site_profile");
            return;
        }

        RequireText(section.SiteId, "site_profile.site_id", errors);
        RequireText(section.SiteName, "site_profile.site_name", errors);
        RequireText(section.Governorate, "site_profile.governorate", errors);
        RequireText(section.District, "site_profile.district", errors);
        RequireText(section.Country, "site_profile.country", errors);

        ValidateSiteLocation(section.Location, errors);
        ValidateSiteMetrics(section.SiteMetrics, errors);
    }

    private static void ValidateSiteLocation(SiteLocation? location, List<PipelineValidationError> errors)
    {
        if (location is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "site_profile.location", "Required object is missing."));
            return;
        }

        RequirePresent(location.CentroidLat, "site_profile.location.centroid_lat", errors);
        RequirePresent(location.CentroidLon, "site_profile.location.centroid_lon", errors);
        RequireText(location.UtmZone, "site_profile.location.utm_zone", errors);
        RequirePresent(location.UtmEpsg, "site_profile.location.utm_epsg", errors);

        CheckRange(location.CentroidLat, -90.0, 90.0, "site_profile.location.centroid_lat", errors);
        CheckRange(location.CentroidLon, -180.0, 180.0, "site_profile.location.centroid_lon", errors);

        ValidateBoundingBox(location.BoundingBox, "site_profile.location.bounding_box", errors);
    }

    private static void ValidateBoundingBox(GeoBoundingBox? box, string path, List<PipelineValidationError> errors)
    {
        if (box is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, path, "Required object is missing."));
            return;
        }

        RequirePresent(box.MinLon, $"{path}.min_lon", errors);
        RequirePresent(box.MinLat, $"{path}.min_lat", errors);
        RequirePresent(box.MaxLon, $"{path}.max_lon", errors);
        RequirePresent(box.MaxLat, $"{path}.max_lat", errors);

        CheckRange(box.MinLon, -180.0, 180.0, $"{path}.min_lon", errors);
        CheckRange(box.MaxLon, -180.0, 180.0, $"{path}.max_lon", errors);
        CheckRange(box.MinLat, -90.0, 90.0, $"{path}.min_lat", errors);
        CheckRange(box.MaxLat, -90.0, 90.0, $"{path}.max_lat", errors);

        if (box.MinLon is { } minLon && box.MaxLon is { } maxLon && minLon > maxLon)
        {
            errors.Add(new(PipelineValidationCodes.OrderInvalid, path, "min_lon must not exceed max_lon."));
        }

        if (box.MinLat is { } minLat && box.MaxLat is { } maxLat && minLat > maxLat)
        {
            errors.Add(new(PipelineValidationCodes.OrderInvalid, path, "min_lat must not exceed max_lat."));
        }
    }

    private static void ValidateSiteMetrics(SiteMetrics? metrics, List<PipelineValidationError> errors)
    {
        if (metrics is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "site_profile.site_metrics", "Required object is missing."));
            return;
        }

        RequirePresent(metrics.AreaM2, "site_profile.site_metrics.area_m2", errors);
        RequirePresent(metrics.AreaHa, "site_profile.site_metrics.area_ha", errors);
        RequirePresent(metrics.PerimeterM, "site_profile.site_metrics.perimeter_m", errors);
        RequirePresent(metrics.TotalZones, "site_profile.site_metrics.total_zones", errors);
        RequirePresent(metrics.GridResolutionM, "site_profile.site_metrics.grid_resolution_m", errors);

        CheckPositive(metrics.AreaM2, "site_profile.site_metrics.area_m2", errors);
        CheckPositive(metrics.AreaHa, "site_profile.site_metrics.area_ha", errors);
        CheckPositive(metrics.PerimeterM, "site_profile.site_metrics.perimeter_m", errors);
        CheckAtLeast(metrics.TotalZones, 1, "site_profile.site_metrics.total_zones", errors);
        CheckPositive(metrics.GridResolutionM, "site_profile.site_metrics.grid_resolution_m", errors);

        if (metrics.AreaM2 is { } areaM2 && metrics.AreaHa is { } areaHa
            && Math.Abs(areaM2 / 10_000.0 - areaHa) > PipelineValidationTolerances.AreaConversionHa)
        {
            errors.Add(new(PipelineValidationCodes.TotalMismatch, "site_profile.site_metrics", "area_ha must equal area_m2 / 10,000 within the documented rounding tolerance."));
        }
    }

    // ------------------------------------------------------ analysis_results

    private static void ValidateAnalysisResults(AnalysisResultsSection? section, List<PipelineValidationError> errors)
    {
        if (section is null)
        {
            AddSectionMissing(errors, "analysis_results");
            return;
        }

        if (section.Variables is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "analysis_results.variables", "Required object is missing."));
        }
        else
        {
            foreach (var (name, variable) in section.Variables)
            {
                ValidateAnalysisVariable(variable, $"analysis_results.variables.{name}", errors);
            }
        }

        RequirePresent(section.DataConfidence, "analysis_results.data_confidence", errors);
    }

    private static void ValidateAnalysisVariable(AnalysisVariableSummary? variable, string path, List<PipelineValidationError> errors)
    {
        if (variable is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, path, "Variable entry is null."));
            return;
        }

        if (variable.Stats is { } stats)
        {
            if (stats.Count is { } count && count < 0)
            {
                errors.Add(new(PipelineValidationCodes.ValueOutOfRange, $"{path}.stats.count", "Count must be non-negative."));
            }

            if (stats.Min is { } min && stats.Max is { } max && min > max)
            {
                errors.Add(new(PipelineValidationCodes.OrderInvalid, $"{path}.stats", "min must not exceed max."));
            }

            if (stats.Min is { } minForMedian && stats.Median is { } medianBelow && medianBelow < minForMedian)
            {
                errors.Add(new(PipelineValidationCodes.OrderInvalid, $"{path}.stats.median", "median must not be below min."));
            }

            if (stats.Max is { } maxForMedian && stats.Median is { } medianAbove && medianAbove > maxForMedian)
            {
                errors.Add(new(PipelineValidationCodes.OrderInvalid, $"{path}.stats.median", "median must not exceed max."));
            }

            if (stats.Min is { } minForMean && stats.Mean is { } meanBelow && meanBelow < minForMean)
            {
                errors.Add(new(PipelineValidationCodes.OrderInvalid, $"{path}.stats.mean", "mean must not be below min."));
            }

            if (stats.Max is { } maxForMean && stats.Mean is { } meanAbove && meanAbove > maxForMean)
            {
                errors.Add(new(PipelineValidationCodes.OrderInvalid, $"{path}.stats.mean", "mean must not exceed max."));
            }
        }

        if (variable.Availability is { } availability)
        {
            if (availability.Available is { } available && available < 0)
            {
                errors.Add(new(PipelineValidationCodes.ValueOutOfRange, $"{path}.availability.available", "Count must be non-negative."));
            }

            if (availability.Total is { } total && total < 0)
            {
                errors.Add(new(PipelineValidationCodes.ValueOutOfRange, $"{path}.availability.total", "Count must be non-negative."));
            }

            if (availability.Available is { } availableValue && availability.Total is { } totalValue
                && availableValue > totalValue)
            {
                errors.Add(new(PipelineValidationCodes.OrderInvalid, $"{path}.availability", "available must not exceed total."));
            }

            CheckRange(availability.CoveragePct, 0.0, 100.0, $"{path}.availability.coverage_pct", errors);
        }
    }

    // ---------------------------------------------------------- thermal_risk

    private static ZoneContext ValidateThermalRisk(
        ThermalRiskSection? section,
        PipelineSchemaInformation? schema,
        int? totalZones,
        List<PipelineValidationError> errors)
    {
        if (section is null)
        {
            AddSectionMissing(errors, "thermal_risk");
            return new ZoneContext(null, totalZones);
        }

        ValidateFormula(section.Formula, schema, errors);
        ValidateTriStatistics(section.SiteStatistics, errors);
        ValidateClassification(section.Classification, totalZones, errors);
        ValidateDistribution(section.Distribution, totalZones, errors);
        var knownZoneIds = ValidateZoneScores(section.ZoneScores, totalZones, errors);

        return new ZoneContext(knownZoneIds, totalZones);
    }

    private static void ValidateFormula(
        TriFormula? formula,
        PipelineSchemaInformation? schema,
        List<PipelineValidationError> errors)
    {
        if (formula is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "thermal_risk.formula", "Required object is missing."));
            return;
        }

        ValidateWeights(formula.Weights, "thermal_risk.formula.weights", errors);

        if (formula.Weights is { } formulaWeights
            && schema?.TriActiveWeights is { } schemaWeights
            && AllWeightsPresent(formulaWeights)
            && AllWeightsPresent(schemaWeights)
            && !WeightsEqual(formulaWeights, schemaWeights))
        {
            errors.Add(new(
                PipelineValidationCodes.TotalMismatch,
                "thermal_risk.formula.weights",
                "Formula weights must match _schema.tri_active_weights."));
        }
    }

    private static void ValidateTriStatistics(TriStatistics? stats, List<PipelineValidationError> errors)
    {
        if (stats is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "thermal_risk.site_statistics", "Required object is missing."));
            return;
        }

        const string path = "thermal_risk.site_statistics";
        RequirePresent(stats.Min, $"{path}.min", errors);
        RequirePresent(stats.Max, $"{path}.max", errors);
        RequirePresent(stats.Mean, $"{path}.mean", errors);
        RequirePresent(stats.Median, $"{path}.median", errors);
        RequirePresent(stats.P75, $"{path}.p75", errors);
        RequirePresent(stats.P90, $"{path}.p90", errors);

        CheckRange(stats.Min, 0.0, 1.0, $"{path}.min", errors, PipelineValidationTolerances.TriValue);
        CheckRange(stats.Max, 0.0, 1.0, $"{path}.max", errors, PipelineValidationTolerances.TriValue);
        CheckRange(stats.Mean, 0.0, 1.0, $"{path}.mean", errors, PipelineValidationTolerances.TriValue);
        CheckRange(stats.Median, 0.0, 1.0, $"{path}.median", errors, PipelineValidationTolerances.TriValue);
        CheckRange(stats.P75, 0.0, 1.0, $"{path}.p75", errors, PipelineValidationTolerances.TriValue);
        CheckRange(stats.P90, 0.0, 1.0, $"{path}.p90", errors, PipelineValidationTolerances.TriValue);

        if (stats.Min is { } min && stats.Max is { } max)
        {
            if (min > max)
            {
                errors.Add(new(PipelineValidationCodes.OrderInvalid, path, "min must not exceed max."));
            }

            CheckBetween(min, max, stats.Mean, $"{path}.mean", errors);
            CheckBetween(min, max, stats.Median, $"{path}.median", errors);
            CheckBetween(min, max, stats.P75, $"{path}.p75", errors);
            CheckBetween(min, max, stats.P90, $"{path}.p90", errors);
        }
    }

    private static void ValidateClassification(
        TriClassification? classification,
        int? totalZones,
        List<PipelineValidationError> errors)
    {
        if (classification is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "thermal_risk.classification", "Required object is missing."));
            return;
        }

        ValidateThresholds(classification.Thresholds, errors);

        if (classification.Counts is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "thermal_risk.classification.counts", "Required object is missing."));
        }
        else
        {
            var counts = classification.Counts;
            const string path = "thermal_risk.classification.counts";
            RequirePresent(counts.Acceptable, $"{path}.acceptable", errors);
            RequirePresent(counts.Moderate, $"{path}.moderate", errors);
            RequirePresent(counts.Problem, $"{path}.problem", errors);
            CheckAtLeast(counts.Acceptable, 0, $"{path}.acceptable", errors);
            CheckAtLeast(counts.Moderate, 0, $"{path}.moderate", errors);
            CheckAtLeast(counts.Problem, 0, $"{path}.problem", errors);

            if (TrySumInts([counts.Acceptable, counts.Moderate, counts.Problem], out var countSum)
                && totalZones is { } total
                && countSum != total)
            {
                errors.Add(new(PipelineValidationCodes.TotalMismatch, path, $"Class counts must sum to site_metrics.total_zones ({total})."));
            }
        }

        if (classification.Percentages is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "thermal_risk.classification.percentages", "Required object is missing."));
        }
        else
        {
            var percentages = classification.Percentages;
            const string path = "thermal_risk.classification.percentages";
            RequirePresent(percentages.Acceptable, $"{path}.acceptable", errors);
            RequirePresent(percentages.Moderate, $"{path}.moderate", errors);
            RequirePresent(percentages.Problem, $"{path}.problem", errors);
            CheckRange(percentages.Acceptable, 0.0, 100.0, $"{path}.acceptable", errors);
            CheckRange(percentages.Moderate, 0.0, 100.0, $"{path}.moderate", errors);
            CheckRange(percentages.Problem, 0.0, 100.0, $"{path}.problem", errors);

            if (TrySumDoubles([percentages.Acceptable, percentages.Moderate, percentages.Problem], out var percentSum)
                && Math.Abs(percentSum - 100.0) > PipelineValidationTolerances.PercentageTotal)
            {
                errors.Add(new(PipelineValidationCodes.PercentageMismatch, path, "Class percentages must sum to approximately 100."));
            }
        }
    }

    private static void ValidateThresholds(TriThresholds? thresholds, List<PipelineValidationError> errors)
    {
        if (thresholds is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "thermal_risk.classification.thresholds", "Required object is missing."));
            return;
        }

        ValidateThresholdBand(thresholds.Acceptable, "thermal_risk.classification.thresholds.acceptable", errors);
        ValidateThresholdBand(thresholds.Moderate, "thermal_risk.classification.thresholds.moderate", errors);
        ValidateThresholdBand(thresholds.Problem, "thermal_risk.classification.thresholds.problem", errors);

        // Band ordering only. Inclusive/exclusive semantics at the shared boundaries
        // (0.35 / 0.60) are explicitly pending AI/Data and are never inferred here.
        if (thresholds.Acceptable is { Min: { } acceptableMin, Max: { } acceptableMax }
            && thresholds.Moderate is { Min: { } moderateMin, Max: { } moderateMax }
            && thresholds.Problem is { Min: { } problemMin, Max: { } problemMax }
            && (acceptableMin > moderateMin || moderateMin > problemMin
                || acceptableMax > moderateMax || moderateMax > problemMax))
        {
            errors.Add(new(
                PipelineValidationCodes.OrderInvalid,
                "thermal_risk.classification.thresholds",
                "Threshold bands must be ordered acceptable -> moderate -> problem."));
        }
    }

    private static void ValidateThresholdBand(TriThresholdBand? band, string path, List<PipelineValidationError> errors)
    {
        if (band is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, path, "Required object is missing."));
            return;
        }

        RequirePresent(band.Min, $"{path}.min", errors);
        RequirePresent(band.Max, $"{path}.max", errors);
        CheckRange(band.Min, 0.0, 1.0, $"{path}.min", errors, PipelineValidationTolerances.TriValue);
        CheckRange(band.Max, 0.0, 1.0, $"{path}.max", errors, PipelineValidationTolerances.TriValue);

        if (band.Min is { } min && band.Max is { } max && min > max)
        {
            errors.Add(new(PipelineValidationCodes.OrderInvalid, path, "min must not exceed max."));
        }
    }

    private static void ValidateDistribution(
        List<TriDistributionBin>? distribution,
        int? totalZones,
        List<PipelineValidationError> errors)
    {
        if (distribution is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "thermal_risk.distribution", "Required array is missing."));
            return;
        }

        for (var i = 0; i < distribution.Count; i++)
        {
            var bin = distribution[i];
            var path = $"thermal_risk.distribution[{i}]";
            if (bin is null)
            {
                errors.Add(new(PipelineValidationCodes.FieldRequired, path, "Distribution bin is null."));
                continue;
            }

            CheckAtLeast(bin.ZoneCount, 0, $"{path}.zone_count", errors);
            CheckRange(bin.Pct, 0.0, 100.0, $"{path}.pct", errors);
        }

        // The contract documents 10 bins covering [0,1] but its own sample shows only partial
        // bins; totals are only reconcilable when the sample contains complete 10-bin data.
        if (distribution.Count == 10
            && totalZones is { } total
            && distribution.All(b => b?.ZoneCount is not null)
            && distribution.Sum(b => b!.ZoneCount!.Value) != total)
        {
            errors.Add(new(
                PipelineValidationCodes.TotalMismatch,
                "thermal_risk.distribution",
                $"Distribution zone counts must sum to site_metrics.total_zones ({total})."));
        }
    }

    private static HashSet<string>? ValidateZoneScores(
        List<ZoneScore>? zoneScores,
        int? totalZones,
        List<PipelineValidationError> errors)
    {
        if (zoneScores is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "thermal_risk.zone_scores", "Required array is missing."));
            return null;
        }

        var knownZoneIds = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < zoneScores.Count; i++)
        {
            var zone = zoneScores[i];
            var path = $"thermal_risk.zone_scores[{i}]";
            if (zone is null)
            {
                errors.Add(new(PipelineValidationCodes.FieldRequired, path, "Zone entry is null."));
                continue;
            }

            RequireText(zone.ZoneId, $"{path}.zone_id", errors);
            if (!string.IsNullOrWhiteSpace(zone.ZoneId) && !knownZoneIds.Add(zone.ZoneId))
            {
                errors.Add(new(PipelineValidationCodes.DuplicateValue, $"{path}.zone_id", "zone_id must be unique."));
            }

            RequirePresent(zone.TriScore, $"{path}.tri_score", errors);
            CheckRange(zone.TriScore, 0.0, 1.0, $"{path}.tri_score", errors, PipelineValidationTolerances.TriValue);
            RequirePresent(zone.ConditionClass, $"{path}.condition_class", errors);
            RequirePresent(zone.TriPercentile, $"{path}.tri_percentile", errors);
            CheckRange(zone.TriPercentile, 0.0, 100.0, $"{path}.tri_percentile", errors);
            RequirePresent(zone.DominantCause, $"{path}.dominant_cause", errors);

            // Array order is intentionally not validated: the contract documents DESC sorting but
            // does not define tie-breaks, and order is never treated as geometry identity.
        }

        if (totalZones is { } total && zoneScores.Count != total)
        {
            errors.Add(new(
                PipelineValidationCodes.TotalMismatch,
                "thermal_risk.zone_scores",
                $"zone_scores has {zoneScores.Count} entries but site_metrics.total_zones is {total}."));
        }

        return knownZoneIds;
    }

    // ----------------------------------------------------------- problem_areas

    private static void ValidateProblemAreas(ProblemAreasSection? section, ZoneContext zones, List<PipelineValidationError> errors)
    {
        if (section is null)
        {
            AddSectionMissing(errors, "problem_areas");
            return;
        }

        ValidateProblemAreasSummary(section.Summary, errors);
        var clusterIds = ValidateHotspotClusters(section.HotspotClusters, zones, errors);
        ValidateTopIndividualZones(section.TopIndividualZones, zones, clusterIds, errors);
    }

    private static void ValidateProblemAreasSummary(ProblemAreasSummary? summary, List<PipelineValidationError> errors)
    {
        if (summary is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "problem_areas.summary", "Required object is missing."));
            return;
        }

        const string path = "problem_areas.summary";
        RequirePresent(summary.TotalHotspotZones, $"{path}.total_hotspot_zones", errors);
        RequirePresent(summary.TotalProblemZones, $"{path}.total_problem_zones", errors);
        RequirePresent(summary.TotalModerateZones, $"{path}.total_moderate_zones", errors);
        RequirePresent(summary.HotspotClusterCount, $"{path}.hotspot_cluster_count", errors);
        RequirePresent(summary.HotspotTotalAreaM2, $"{path}.hotspot_total_area_m2", errors);
        RequirePresent(summary.HotspotPctOfSite, $"{path}.hotspot_pct_of_site", errors);

        CheckAtLeast(summary.TotalHotspotZones, 0, $"{path}.total_hotspot_zones", errors);
        CheckAtLeast(summary.TotalProblemZones, 0, $"{path}.total_problem_zones", errors);
        CheckAtLeast(summary.TotalModerateZones, 0, $"{path}.total_moderate_zones", errors);
        CheckAtLeast(summary.HotspotClusterCount, 0, $"{path}.hotspot_cluster_count", errors);
        CheckAtLeast(summary.HotspotTotalAreaM2, 0.0, $"{path}.hotspot_total_area_m2", errors);
        CheckRange(summary.HotspotPctOfSite, 0.0, 100.0, $"{path}.hotspot_pct_of_site", errors);
    }

    private static HashSet<int>? ValidateHotspotClusters(
        List<HotspotCluster>? clusters,
        ZoneContext zones,
        List<PipelineValidationError> errors)
    {
        if (clusters is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "problem_areas.hotspot_clusters", "Required array is missing."));
            return null;
        }

        var clusterIds = new HashSet<int>();
        var clusterRanks = new HashSet<int>();

        for (var i = 0; i < clusters.Count; i++)
        {
            var cluster = clusters[i];
            var path = $"problem_areas.hotspot_clusters[{i}]";
            if (cluster is null)
            {
                errors.Add(new(PipelineValidationCodes.FieldRequired, path, "Cluster entry is null."));
                continue;
            }

            RequirePresent(cluster.ClusterId, $"{path}.cluster_id", errors);
            if (cluster.ClusterId is { } clusterId && !clusterIds.Add(clusterId))
            {
                errors.Add(new(PipelineValidationCodes.DuplicateValue, $"{path}.cluster_id", "cluster_id must be unique."));
            }

            RequirePresent(cluster.ClusterRank, $"{path}.cluster_rank", errors);
            if (cluster.ClusterRank is { } clusterRank)
            {
                CheckAtLeast(clusterRank, 1, $"{path}.cluster_rank", errors);
                if (!clusterRanks.Add(clusterRank))
                {
                    errors.Add(new(PipelineValidationCodes.DuplicateValue, $"{path}.cluster_rank", "cluster_rank must be unique."));
                }
            }

            RequirePresent(cluster.ZoneCount, $"{path}.zone_count", errors);
            CheckAtLeast(cluster.ZoneCount, 0, $"{path}.zone_count", errors);

            if (cluster.ZoneIds is null)
            {
                errors.Add(new(PipelineValidationCodes.FieldRequired, $"{path}.zone_ids", "Required array is missing."));
            }
            else
            {
                for (var z = 0; z < cluster.ZoneIds.Count; z++)
                {
                    CheckZoneReference(cluster.ZoneIds[z], $"{path}.zone_ids[{z}]", zones.KnownZoneIds, errors);
                }
            }

            if (cluster.TriStats is { } triStats)
            {
                CheckRange(triStats.Mean, 0.0, 1.0, $"{path}.tri_stats.mean", errors, PipelineValidationTolerances.TriValue);
                CheckRange(triStats.Max, 0.0, 1.0, $"{path}.tri_stats.max", errors, PipelineValidationTolerances.TriValue);
                CheckRange(triStats.Min, 0.0, 1.0, $"{path}.tri_stats.min", errors, PipelineValidationTolerances.TriValue);

                if (triStats.Min is { } min && triStats.Mean is { } mean && triStats.Max is { } max
                    && !(min <= mean && mean <= max))
                {
                    errors.Add(new(PipelineValidationCodes.OrderInvalid, $"{path}.tri_stats", "min <= mean <= max is required."));
                }
            }

            if (cluster.BoundingBox is { } box)
            {
                ValidateBoundingBox(box, $"{path}.bounding_box", errors);
            }

            if (cluster.Centroid is { } centroid)
            {
                ValidateCentroid(centroid, $"{path}.centroid", errors);
            }

            CheckAtLeast(cluster.TotalAreaM2, 0.0, $"{path}.total_area_m2", errors);
        }

        return clusterIds;
    }

    private static void ValidateTopIndividualZones(
        List<TopIndividualZone>? topZones,
        ZoneContext zones,
        HashSet<int>? clusterIds,
        List<PipelineValidationError> errors)
    {
        if (topZones is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "problem_areas.top_individual_zones", "Required array is missing."));
            return;
        }

        for (var i = 0; i < topZones.Count; i++)
        {
            var zone = topZones[i];
            var path = $"problem_areas.top_individual_zones[{i}]";
            if (zone is null)
            {
                errors.Add(new(PipelineValidationCodes.FieldRequired, path, "Zone entry is null."));
                continue;
            }

            RequireText(zone.ZoneId, $"{path}.zone_id", errors);
            CheckZoneReference(zone.ZoneId, $"{path}.zone_id", zones.KnownZoneIds, errors);

            RequirePresent(zone.TriScore, $"{path}.tri_score", errors);
            CheckRange(zone.TriScore, 0.0, 1.0, $"{path}.tri_score", errors, PipelineValidationTolerances.TriValue);
            RequirePresent(zone.ConditionClass, $"{path}.condition_class", errors);
            RequirePresent(zone.IsHotspot, $"{path}.is_hotspot", errors);

            if (zone.ClusterId is { } clusterId && clusterIds is not null && !clusterIds.Contains(clusterId))
            {
                errors.Add(new(PipelineValidationCodes.UnknownReference, $"{path}.cluster_id", "cluster_id does not exist in problem_areas.hotspot_clusters."));
            }

            if (zone.ClusterRank is { } clusterRank)
            {
                CheckAtLeast(clusterRank, 1, $"{path}.cluster_rank", errors);
            }

            if (zone.Centroid is { } centroid)
            {
                ValidateCentroid(centroid, $"{path}.centroid", errors);
            }
        }
    }

    private static void ValidateCentroid(GeoPoint centroid, string path, List<PipelineValidationError> errors)
    {
        RequirePresent(centroid.Lat, $"{path}.lat", errors);
        RequirePresent(centroid.Lon, $"{path}.lon", errors);
        CheckRange(centroid.Lat, -90.0, 90.0, $"{path}.lat", errors);
        CheckRange(centroid.Lon, -180.0, 180.0, $"{path}.lon", errors);
    }

    // ------------------------------------------------------- cause_attribution

    private static void ValidateCauseAttribution(CauseAttributionSection? section, ZoneContext zones, List<PipelineValidationError> errors)
    {
        if (section is null)
        {
            AddSectionMissing(errors, "cause_attribution");
            return;
        }

        ValidateCauseDistribution(section.CauseDistribution, zones, errors);
        ValidateSiteMeanAttribution(section.SiteMeanAttributionPct, errors);
        ValidateFactorDetails(section.FactorDetails, zones, errors);
    }

    private static void ValidateCauseDistribution(
        List<CauseDistributionRow>? rows,
        ZoneContext zones,
        List<PipelineValidationError> errors)
    {
        if (rows is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "cause_attribution.cause_distribution", "Required array is missing."));
            return;
        }

        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var path = $"cause_attribution.cause_distribution[{i}]";
            if (row is null)
            {
                errors.Add(new(PipelineValidationCodes.FieldRequired, path, "Distribution row is null."));
                continue;
            }

            RequirePresent(row.Factor, $"{path}.factor", errors);
            RequirePresent(row.Zones, $"{path}.zones", errors);
            CheckAtLeast(row.Zones, 0, $"{path}.zones", errors);
            RequirePresent(row.Pct, $"{path}.pct", errors);
            CheckRange(row.Pct, 0.0, 100.0, $"{path}.pct", errors);
        }

        if (TrySumDoubles(rows.Select(r => r?.Pct), out var percentSum)
            && Math.Abs(percentSum - 100.0) > PipelineValidationTolerances.PercentageTotal)
        {
            errors.Add(new(PipelineValidationCodes.PercentageMismatch, "cause_attribution.cause_distribution", "Cause percentages must sum to approximately 100."));
        }

        if (TrySumInts(rows.Select(r => r?.Zones), out var zoneSum)
            && zones.TotalZones is { } total
            && zoneSum != total)
        {
            errors.Add(new(
                PipelineValidationCodes.TotalMismatch,
                "cause_attribution.cause_distribution",
                $"Dominant-cause zone counts must sum to site_metrics.total_zones ({total})."));
        }
    }

    private static void ValidateSiteMeanAttribution(CauseMeanAttribution? attribution, List<PipelineValidationError> errors)
    {
        if (attribution is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "cause_attribution.site_mean_attribution_pct", "Required object is missing."));
            return;
        }

        const string path = "cause_attribution.site_mean_attribution_pct";
        RequirePresent(attribution.Lst, $"{path}.LST", errors);
        RequirePresent(attribution.Ndvi, $"{path}.NDVI", errors);
        RequirePresent(attribution.Isf, $"{path}.ISF", errors);
        RequirePresent(attribution.Svf, $"{path}.SVF", errors);
        RequirePresent(attribution.Solar, $"{path}.Solar", errors);
        RequirePresent(attribution.Bcr, $"{path}.BCR", errors);

        CheckRange(attribution.Lst, 0.0, 100.0, $"{path}.LST", errors);
        CheckRange(attribution.Ndvi, 0.0, 100.0, $"{path}.NDVI", errors);
        CheckRange(attribution.Isf, 0.0, 100.0, $"{path}.ISF", errors);
        CheckRange(attribution.Svf, 0.0, 100.0, $"{path}.SVF", errors);
        CheckRange(attribution.Solar, 0.0, 100.0, $"{path}.Solar", errors);
        CheckRange(attribution.Bcr, 0.0, 100.0, $"{path}.BCR", errors);

        if (TrySumDoubles([attribution.Lst, attribution.Ndvi, attribution.Isf, attribution.Svf, attribution.Solar, attribution.Bcr], out var sum)
            && Math.Abs(sum - 100.0) > PipelineValidationTolerances.PercentageTotal)
        {
            errors.Add(new(PipelineValidationCodes.PercentageMismatch, path, "Mean attribution percentages must sum to approximately 100."));
        }
    }

    private static void ValidateFactorDetails(List<FactorDetail>? details, ZoneContext zones, List<PipelineValidationError> errors)
    {
        if (details is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "cause_attribution.factor_details", "Required array is missing."));
            return;
        }

        for (var i = 0; i < details.Count; i++)
        {
            var detail = details[i];
            var path = $"cause_attribution.factor_details[{i}]";
            if (detail is null)
            {
                errors.Add(new(PipelineValidationCodes.FieldRequired, path, "Factor detail row is null."));
                continue;
            }

            RequirePresent(detail.Factor, $"{path}.factor", errors);
            CheckAtLeast(detail.ZonesCount, 0, $"{path}.zones_count", errors);
            CheckRange(detail.ZonesPct, 0.0, 100.0, $"{path}.zones_pct", errors);
            CheckRange(detail.MeanAttributionPct, 0.0, 100.0, $"{path}.mean_attribution_pct", errors);

            if (detail.TopZones is null)
            {
                continue;
            }

            for (var z = 0; z < detail.TopZones.Count; z++)
            {
                var topZone = detail.TopZones[z];
                var zonePath = $"{path}.top_zones[{z}]";
                if (topZone is null)
                {
                    errors.Add(new(PipelineValidationCodes.FieldRequired, zonePath, "Top zone entry is null."));
                    continue;
                }

                RequireText(topZone.ZoneId, $"{zonePath}.zone_id", errors);
                CheckZoneReference(topZone.ZoneId, $"{zonePath}.zone_id", zones.KnownZoneIds, errors);
                CheckRange(topZone.TriScore, 0.0, 1.0, $"{zonePath}.tri_score", errors, PipelineValidationTolerances.TriValue);
                CheckRange(topZone.AttributionPct, 0.0, 100.0, $"{zonePath}.attribution_pct", errors);
            }
        }
    }

    // -------------------------------------------------------- recommendations

    private static void ValidateRecommendations(RecommendationsSection? section, ZoneContext zones, List<PipelineValidationError> errors)
    {
        if (section is null)
        {
            AddSectionMissing(errors, "recommendations");
            return;
        }

        ValidatePriorityBreakdown(section, zones, errors);

        RequirePresent(section.ZonesWithInterventions, "recommendations.zones_with_interventions", errors);
        CheckAtLeast(section.ZonesWithInterventions, 0, "recommendations.zones_with_interventions", errors);

        if (section.InterventionTally is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "recommendations.intervention_tally", "Required object is missing."));
        }
        else
        {
            foreach (var (interventionId, count) in section.InterventionTally)
            {
                if (count < 0)
                {
                    errors.Add(new(PipelineValidationCodes.ValueOutOfRange, $"recommendations.intervention_tally.{interventionId}", "Count must be non-negative."));
                }
            }
        }

        ValidateZoneRecommendations(section.ZoneRecommendations, zones, errors);
    }

    private static void ValidatePriorityBreakdown(RecommendationsSection section, ZoneContext zones, List<PipelineValidationError> errors)
    {
        if (section.PriorityBreakdown is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "recommendations.priority_breakdown", "Required object is missing."));
            return;
        }

        var breakdown = section.PriorityBreakdown;
        const string path = "recommendations.priority_breakdown";
        RequirePresent(breakdown.Immediate, $"{path}.immediate", errors);
        RequirePresent(breakdown.Planned, $"{path}.planned", errors);
        RequirePresent(breakdown.Preventive, $"{path}.preventive", errors);
        RequirePresent(breakdown.None, $"{path}.none", errors);

        CheckAtLeast(breakdown.Immediate, 0, $"{path}.immediate", errors);
        CheckAtLeast(breakdown.Planned, 0, $"{path}.planned", errors);
        CheckAtLeast(breakdown.Preventive, 0, $"{path}.preventive", errors);
        CheckAtLeast(breakdown.None, 0, $"{path}.none", errors);

        if (TrySumInts([breakdown.Immediate, breakdown.Planned, breakdown.Preventive, breakdown.None], out var all)
            && zones.TotalZones is { } total
            && all != total)
        {
            errors.Add(new(PipelineValidationCodes.TotalMismatch, path, $"Priority counts must sum to site_metrics.total_zones ({total})."));
        }

        // Contract sample: zones_with_interventions = immediate + planned + preventive (293 = 18+95+180).
        if (TrySumInts([breakdown.Immediate, breakdown.Planned, breakdown.Preventive], out var withInterventions)
            && section.ZonesWithInterventions is { } zonesWithInterventions
            && withInterventions != zonesWithInterventions)
        {
            errors.Add(new(PipelineValidationCodes.TotalMismatch, path, "immediate + planned + preventive must equal zones_with_interventions."));
        }
    }

    private static void ValidateZoneRecommendations(
        List<ZoneRecommendation>? zoneRecommendations,
        ZoneContext zones,
        List<PipelineValidationError> errors)
    {
        if (zoneRecommendations is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "recommendations.zone_recommendations", "Required array is missing."));
            return;
        }

        for (var i = 0; i < zoneRecommendations.Count; i++)
        {
            var zone = zoneRecommendations[i];
            var path = $"recommendations.zone_recommendations[{i}]";
            if (zone is null)
            {
                errors.Add(new(PipelineValidationCodes.FieldRequired, path, "Zone recommendation entry is null."));
                continue;
            }

            RequireText(zone.ZoneId, $"{path}.zone_id", errors);
            CheckZoneReference(zone.ZoneId, $"{path}.zone_id", zones.KnownZoneIds, errors);
            RequirePresent(zone.InterventionPriority, $"{path}.intervention_priority", errors);
            CheckRange(zone.TriScore, 0.0, 1.0, $"{path}.tri_score", errors, PipelineValidationTolerances.TriValue);

            if (zone.Interventions is null || zone.Interventions.Count == 0)
            {
                errors.Add(new(PipelineValidationCodes.FieldRequired, $"{path}.interventions", "At least one intervention is required for a listed zone."));
                continue;
            }

            var ranks = new HashSet<int>();
            for (var k = 0; k < zone.Interventions.Count; k++)
            {
                var intervention = zone.Interventions[k];
                var interventionPath = $"{path}.interventions[{k}]";
                if (intervention is null)
                {
                    errors.Add(new(PipelineValidationCodes.FieldRequired, interventionPath, "Intervention entry is null."));
                    continue;
                }

                RequirePresent(intervention.Rank, $"{interventionPath}.rank", errors);
                if (intervention.Rank is { } rank)
                {
                    CheckAtLeast(rank, 1, $"{interventionPath}.rank", errors);
                    if (!ranks.Add(rank))
                    {
                        errors.Add(new(PipelineValidationCodes.DuplicateValue, $"{interventionPath}.rank", "Intervention ranks must be unique within a zone."));
                    }
                }

                RequireText(intervention.Id, $"{interventionPath}.id", errors);
                RequireText(intervention.NameEn, $"{interventionPath}.name_en", errors);
                RequireText(intervention.NameAr, $"{interventionPath}.name_ar", errors);
                RequirePresent(intervention.CostEgpZone, $"{interventionPath}.cost_egp_zone", errors);
                CheckNonNegative(intervention.CostEgpZone, $"{interventionPath}.cost_egp_zone", errors);
            }
        }
    }

    // ---------------------------------------------------------- expected_impact

    private static void ValidateExpectedImpact(ExpectedImpactSection? section, ZoneContext zones, List<PipelineValidationError> errors)
    {
        if (section is null)
        {
            AddSectionMissing(errors, "expected_impact");
            return;
        }

        CheckAtLeast(section.ZonesAssessed, 0, "expected_impact.zones_assessed", errors);

        if (section.Aggregate is { } aggregate)
        {
            const string path = "expected_impact.aggregate";
            CheckFinite(aggregate.MeanDeltaLstC, $"{path}.mean_delta_lst_c", errors);
            CheckFinite(aggregate.MeanDeltaTriAbs, $"{path}.mean_delta_tri_abs", errors);
            CheckFinite(aggregate.MeanDeltaUtciC, $"{path}.mean_delta_utci_c", errors);
            CheckFinite(aggregate.TotalDeltaTriAllPriorityZones, $"{path}.total_delta_tri_all_priority_zones", errors);
        }

        ValidateImpactStats(section.PreIntervention, "expected_impact.pre_intervention", errors);
        ValidateImpactStats(section.PostInterventionEstimate, "expected_impact.post_intervention_estimate", errors);

        if (section.PerZone is null)
        {
            return;
        }

        for (var i = 0; i < section.PerZone.Count; i++)
        {
            var zone = section.PerZone[i];
            var path = $"expected_impact.per_zone[{i}]";
            if (zone is null)
            {
                errors.Add(new(PipelineValidationCodes.FieldRequired, path, "Per-zone entry is null."));
                continue;
            }

            RequireText(zone.ZoneId, $"{path}.zone_id", errors);
            CheckZoneReference(zone.ZoneId, $"{path}.zone_id", zones.KnownZoneIds, errors);
            CheckRange(zone.TriBefore, 0.0, 1.0, $"{path}.tri_before", errors, PipelineValidationTolerances.TriValue);
            CheckRange(zone.TriAfter, 0.0, 1.0, $"{path}.tri_after", errors, PipelineValidationTolerances.TriValue);
            CheckFinite(zone.DeltaLstC, $"{path}.delta_lst_c", errors);
            CheckFinite(zone.DeltaUtciC, $"{path}.delta_utci_c", errors);
        }
    }

    private static void ValidateImpactStats(ExpectedImpactStats? stats, string path, List<PipelineValidationError> errors)
    {
        if (stats is null)
        {
            return;
        }

        CheckRange(stats.MeanTri, 0.0, 1.0, $"{path}.mean_tri", errors, PipelineValidationTolerances.TriValue);
        CheckRange(stats.MaxTri, 0.0, 1.0, $"{path}.max_tri", errors, PipelineValidationTolerances.TriValue);
        CheckRange(stats.MedianTri, 0.0, 1.0, $"{path}.median_tri", errors, PipelineValidationTolerances.TriValue);

        if (stats.MaxTri is { } maxTri)
        {
            if (stats.MeanTri is { } meanTri && meanTri > maxTri)
            {
                errors.Add(new(PipelineValidationCodes.OrderInvalid, $"{path}.mean_tri", "mean_tri must not exceed max_tri."));
            }

            if (stats.MedianTri is { } medianTri && medianTri > maxTri)
            {
                errors.Add(new(PipelineValidationCodes.OrderInvalid, $"{path}.median_tri", "median_tri must not exceed max_tri."));
            }
        }
    }

    // ------------------------------------------------------------ cost_estimate

    private static void ValidateCostEstimate(
        CostEstimateSection? section,
        int? zonesWithInterventions,
        List<PipelineValidationError> errors)
    {
        if (section is null)
        {
            AddSectionMissing(errors, "cost_estimate");
            return;
        }

        if (string.IsNullOrWhiteSpace(section.Currency))
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "cost_estimate.currency", "Required field is missing or empty."));
        }
        else if (!string.Equals(section.Currency, "EGP", StringComparison.Ordinal))
        {
            errors.Add(new(PipelineValidationCodes.FieldInvalid, "cost_estimate.currency", "Schema version 2.0 fixes currency to 'EGP'."));
        }

        if (section.PriceYear is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "cost_estimate.price_year", "Required field is missing."));
        }
        else if (section.PriceYear != 2026)
        {
            errors.Add(new(PipelineValidationCodes.FieldInvalid, "cost_estimate.price_year", "Schema version 2.0 fixes price_year to 2026."));
        }

        RequirePresent(section.TotalCostEgp, "cost_estimate.total_cost_egp", errors);
        CheckNonNegative(section.TotalCostEgp, "cost_estimate.total_cost_egp", errors);

        ValidateCostByPriority(section, errors);
        ValidateCostByIntervention(section, errors);

        if (section.RoiMetrics is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "cost_estimate.roi_metrics", "Required object is missing."));
        }
        else
        {
            ValidateRoiMetrics(section.RoiMetrics, section.TotalCostEgp, zonesWithInterventions, errors);
        }
    }

    private static void ValidateCostByPriority(CostEstimateSection section, List<PipelineValidationError> errors)
    {
        if (section.ByPriority is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "cost_estimate.by_priority", "Required object is missing."));
            return;
        }

        var byPriority = section.ByPriority;
        const string path = "cost_estimate.by_priority";
        RequirePresent(byPriority.ImmediateEgp, $"{path}.immediate_egp", errors);
        RequirePresent(byPriority.PlannedEgp, $"{path}.planned_egp", errors);
        RequirePresent(byPriority.PreventiveEgp, $"{path}.preventive_egp", errors);
        CheckNonNegative(byPriority.ImmediateEgp, $"{path}.immediate_egp", errors);
        CheckNonNegative(byPriority.PlannedEgp, $"{path}.planned_egp", errors);
        CheckNonNegative(byPriority.PreventiveEgp, $"{path}.preventive_egp", errors);

        if (TrySumDecimals([byPriority.ImmediateEgp, byPriority.PlannedEgp, byPriority.PreventiveEgp], out var prioritySum)
            && section.TotalCostEgp is { } total
            && !WithinMonetarySum(prioritySum, total))
        {
            errors.Add(new(PipelineValidationCodes.TotalMismatch, path, "By-priority amounts must reconcile with total_cost_egp."));
        }
    }

    private static void ValidateCostByIntervention(CostEstimateSection section, List<PipelineValidationError> errors)
    {
        if (section.ByIntervention is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "cost_estimate.by_intervention", "Required array is missing."));
            return;
        }

        var rows = section.ByIntervention;
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var path = $"cost_estimate.by_intervention[{i}]";
            if (row is null)
            {
                errors.Add(new(PipelineValidationCodes.FieldRequired, path, "Intervention cost row is null."));
                continue;
            }

            RequireText(row.Id, $"{path}.id", errors);
            RequirePresent(row.Zones, $"{path}.zones", errors);
            CheckAtLeast(row.Zones, 0, $"{path}.zones", errors);
            RequirePresent(row.TotalEgp, $"{path}.total_egp", errors);
            CheckNonNegative(row.TotalEgp, $"{path}.total_egp", errors);
            RequirePresent(row.CostEgpM2, $"{path}.cost_egp_m2", errors);
            CheckNonNegative(row.CostEgpM2, $"{path}.cost_egp_m2", errors);
            RequirePresent(row.TotalAreaM2, $"{path}.total_area_m2", errors);
            CheckAtLeast(row.TotalAreaM2, 0.0, $"{path}.total_area_m2", errors);
            RequirePresent(row.PctOfBudget, $"{path}.pct_of_budget", errors);
            CheckRange(row.PctOfBudget, 0.0, 100.0, $"{path}.pct_of_budget", errors);

            if (row.TotalEgp is { } rowTotal && row.CostEgpM2 is { } unitCost && row.TotalAreaM2 is { } area
                && !WithinMonetaryDerived((double)rowTotal, (double)unitCost * area))
            {
                errors.Add(new(PipelineValidationCodes.TotalMismatch, path, "total_egp must reconcile with cost_egp_m2 x total_area_m2 within the documented tolerance."));
            }
        }

        if (rows.All(r => r?.TotalEgp is not null) && section.TotalCostEgp is { } totalCost)
        {
            var rowSum = rows.Sum(r => r!.TotalEgp!.Value);
            if (!WithinMonetarySum(rowSum, totalCost))
            {
                errors.Add(new(PipelineValidationCodes.TotalMismatch, "cost_estimate.by_intervention", "Intervention amounts must reconcile with total_cost_egp."));
            }
        }

        if (rows.All(r => r?.PctOfBudget is not null))
        {
            var pctSum = rows.Sum(r => r!.PctOfBudget!.Value);
            if (Math.Abs(pctSum - 100.0) > PipelineValidationTolerances.PercentageTotal)
            {
                errors.Add(new(PipelineValidationCodes.PercentageMismatch, "cost_estimate.by_intervention", "Budget percentages must sum to approximately 100."));
            }
        }
    }

    private static void ValidateRoiMetrics(
        CostRoiMetrics roi,
        decimal? totalCost,
        int? zonesWithInterventions,
        List<PipelineValidationError> errors)
    {
        if (roi.CostPerTriPointEgp is { } costPerTriPoint)
        {
            if (roi.TriPointsReduced is not { } triPointsReduced)
            {
                errors.Add(new(PipelineValidationCodes.RatioInvalid, "cost_estimate.roi_metrics.cost_per_tri_point_egp", "tri_points_reduced is required when cost_per_tri_point_egp is provided."));
            }
            else if (triPointsReduced == 0.0)
            {
                errors.Add(new(PipelineValidationCodes.RatioInvalid, "cost_estimate.roi_metrics.cost_per_tri_point_egp", "tri_points_reduced must not be zero when cost_per_tri_point_egp is provided."));
            }
            else if (totalCost is { } total
                && !WithinMonetaryDerived((double)costPerTriPoint, (double)total / Math.Abs(triPointsReduced)))
            {
                errors.Add(new(
                    PipelineValidationCodes.RatioInvalid,
                    "cost_estimate.roi_metrics.cost_per_tri_point_egp",
                    "cost_per_tri_point_egp must reconcile with total_cost_egp / |tri_points_reduced| within the documented rounding tolerance."));
            }
        }

        if (roi.CostPerZoneTreatedEgp is { } costPerZone)
        {
            if (zonesWithInterventions == 0)
            {
                errors.Add(new(PipelineValidationCodes.RatioInvalid, "cost_estimate.roi_metrics.cost_per_zone_treated_egp", "zones_with_interventions must not be zero when cost_per_zone_treated_egp is provided."));
            }
            else if (zonesWithInterventions is { } zoneCount && totalCost is { } total
                && !WithinMonetaryDerived((double)costPerZone, (double)total / zoneCount))
            {
                errors.Add(new(
                    PipelineValidationCodes.RatioInvalid,
                    "cost_estimate.roi_metrics.cost_per_zone_treated_egp",
                    "cost_per_zone_treated_egp must reconcile with total_cost_egp / zones_with_interventions within the documented rounding tolerance."));
            }
        }
    }

    // ----------------------------------------------------- future_predictions

    private static void ValidateFuturePredictions(FuturePredictionsSection? section, ZoneContext zones, List<PipelineValidationError> errors)
    {
        if (section is null)
        {
            AddSectionMissing(errors, "future_predictions");
            return;
        }

        if (section.Baseline is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "future_predictions.baseline", "Required object is missing."));
        }
        else
        {
            var baseline = section.Baseline;
            CheckRange(baseline.CurrentMeanTri, 0.0, 1.0, "future_predictions.baseline.current_mean_tri", errors, PipelineValidationTolerances.TriValue);
            CheckAtLeast(baseline.CurrentHotspotZones, 0, "future_predictions.baseline.current_hotspot_zones", errors);
            CheckHotspotUpperBound(baseline.CurrentHotspotZones, "future_predictions.baseline.current_hotspot_zones", zones.TotalZones, errors);
        }

        if (section.ClimateScenarios is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, "future_predictions.climate_scenarios", "Required array is missing."));
            return;
        }

        // Row count is intentionally not enforced: the contract shows 4 rows but does not
        // normatively fix the scenario count; duplicate scenario + horizon pairs are invalid.
        var scenarios = section.ClimateScenarios;
        var seen = new HashSet<(string Scenario, int HorizonYear)>();
        for (var i = 0; i < scenarios.Count; i++)
        {
            var row = scenarios[i];
            var path = $"future_predictions.climate_scenarios[{i}]";
            if (row is null)
            {
                errors.Add(new(PipelineValidationCodes.FieldRequired, path, "Scenario row is null."));
                continue;
            }

            RequireText(row.Scenario, $"{path}.scenario", errors);
            RequirePresent(row.HorizonYear, $"{path}.horizon_year", errors);
            if (row.HorizonYear is { } horizonYear)
            {
                CheckAtLeast(horizonYear, 1, $"{path}.horizon_year", errors);
            }

            if (!string.IsNullOrWhiteSpace(row.Scenario) && row.HorizonYear is { } duplicateYear
                && !seen.Add((row.Scenario, duplicateYear)))
            {
                errors.Add(new(PipelineValidationCodes.DuplicateValue, path, "Duplicate scenario + horizon_year combination."));
            }

            CheckFinite(row.BackgroundWarmingC, $"{path}.background_warming_c", errors);
            CheckFinite(row.UhiAmplificationC, $"{path}.uhi_amplification_c", errors);
            CheckFinite(row.TotalLocalWarmingC, $"{path}.total_local_warming_c", errors);
            RequirePresent(row.ProjectedMeanTri, $"{path}.projected_mean_tri", errors);
            CheckRange(row.ProjectedMeanTri, 0.0, 1.0, $"{path}.projected_mean_tri", errors, PipelineValidationTolerances.TriValue);
            CheckFinite(row.TriIncreaseVsBaseline, $"{path}.tri_increase_vs_baseline", errors);
            CheckAtLeast(row.ProjectedHotspotZonesEstimate, 0, $"{path}.projected_hotspot_zones_estimate", errors);
            CheckHotspotUpperBound(row.ProjectedHotspotZonesEstimate, $"{path}.projected_hotspot_zones_estimate", zones.TotalZones, errors);
        }
    }

    private static void CheckHotspotUpperBound(int? value, string path, int? totalZones, List<PipelineValidationError> errors)
    {
        if (value is { } hotspotZones && totalZones is { } total && hotspotZones > total)
        {
            errors.Add(new(PipelineValidationCodes.ValueOutOfRange, path, $"Hotspot zone count must not exceed site_metrics.total_zones ({total})."));
        }
    }

    // ------------------------------------------------------------------ helpers

    private static void AddSectionMissing(List<PipelineValidationError> errors, string path)
        => errors.Add(new(PipelineValidationCodes.SectionMissing, path, "Required contract section is missing."));

    private static void RequireText(string? value, string path, List<PipelineValidationError> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, path, "Required field is missing or empty."));
        }
    }

    private static void RequirePresent<T>(T? value, string path, List<PipelineValidationError> errors)
        where T : struct
    {
        if (value is null)
        {
            errors.Add(new(PipelineValidationCodes.FieldRequired, path, "Required field is missing."));
        }
    }

    private static void CheckFinite(double? value, string path, List<PipelineValidationError> errors)
    {
        if (value is { } v && !double.IsFinite(v))
        {
            errors.Add(new(PipelineValidationCodes.ValueOutOfRange, path, "Value must be a finite number."));
        }
    }

    private static void CheckRange(
        double? value,
        double min,
        double max,
        string path,
        List<PipelineValidationError> errors,
        double tolerance = 0.0)
    {
        if (value is not { } v)
        {
            return;
        }

        if (!double.IsFinite(v) || v < min - tolerance || v > max + tolerance)
        {
            errors.Add(new(PipelineValidationCodes.ValueOutOfRange, path, $"Value must be within [{min}, {max}]."));
        }
    }

    private static void CheckAtLeast(double? value, double min, string path, List<PipelineValidationError> errors)
    {
        if (value is not { } v)
        {
            return;
        }

        if (!double.IsFinite(v) || v < min)
        {
            errors.Add(new(PipelineValidationCodes.ValueOutOfRange, path, $"Value must be >= {min}."));
        }
    }

    private static void CheckAtLeast(int? value, int min, string path, List<PipelineValidationError> errors)
    {
        if (value is { } v && v < min)
        {
            errors.Add(new(PipelineValidationCodes.ValueOutOfRange, path, $"Value must be >= {min}."));
        }
    }

    private static void CheckPositive(double? value, string path, List<PipelineValidationError> errors)
    {
        if (value is not { } v)
        {
            return;
        }

        if (!double.IsFinite(v) || v <= 0.0)
        {
            errors.Add(new(PipelineValidationCodes.ValueOutOfRange, path, "Value must be greater than zero."));
        }
    }

    private static void CheckNonNegative(decimal? value, string path, List<PipelineValidationError> errors)
    {
        if (value is { } v && v < 0)
        {
            errors.Add(new(PipelineValidationCodes.ValueOutOfRange, path, "Amount must be non-negative."));
        }
    }

    private static void CheckBetween(
        double min,
        double max,
        double? value,
        string path,
        List<PipelineValidationError> errors)
    {
        if (value is not { } v)
        {
            return;
        }

        if (!double.IsFinite(v)
            || v < min - PipelineValidationTolerances.TriValue
            || v > max + PipelineValidationTolerances.TriValue)
        {
            errors.Add(new(PipelineValidationCodes.OrderInvalid, path, $"Value must be between min ({min}) and max ({max})."));
        }
    }

    private static void CheckZoneReference(
        string? zoneId,
        string path,
        IReadOnlySet<string>? knownZoneIds,
        List<PipelineValidationError> errors)
    {
        if (string.IsNullOrWhiteSpace(zoneId) || knownZoneIds is null)
        {
            return;
        }

        if (!knownZoneIds.Contains(zoneId))
        {
            errors.Add(new(PipelineValidationCodes.UnknownReference, path, "Referenced zone_id does not exist in thermal_risk.zone_scores."));
        }
    }

    private static bool TrySumDoubles(IEnumerable<double?> values, out double sum)
    {
        sum = 0.0;
        var any = false;
        foreach (var value in values)
        {
            if (value is not { } v || !double.IsFinite(v))
            {
                return false;
            }

            sum += v;
            any = true;
        }

        return any;
    }

    private static bool TrySumInts(IEnumerable<int?> values, out int sum)
    {
        sum = 0;
        var any = false;
        foreach (var value in values)
        {
            if (value is not { } v)
            {
                return false;
            }

            sum += v;
            any = true;
        }

        return any;
    }

    private static bool TrySumDecimals(IEnumerable<decimal?> values, out decimal sum)
    {
        sum = 0m;
        var any = false;
        foreach (var value in values)
        {
            if (value is not { } v)
            {
                return false;
            }

            sum += v;
            any = true;
        }

        return any;
    }

    private static bool WithinMonetarySum(decimal actual, decimal expected)
        => Math.Abs(actual - expected) <= (decimal)PipelineValidationTolerances.MonetaryAbsoluteEgp;

    private static bool WithinMonetaryDerived(double actual, double expected)
        => Math.Abs(actual - expected)
            <= Math.Max(
                PipelineValidationTolerances.MonetaryAbsoluteEgp,
                Math.Abs(expected) * PipelineValidationTolerances.MonetaryDerivedRelative);

    private static bool AllWeightsPresent(TriFactorWeights weights)
        => weights.Lst is not null
            && weights.Ndvi is not null
            && weights.Isf is not null
            && weights.Svf is not null
            && weights.Solar is not null
            && weights.Bcr is not null;

    private static bool WeightsEqual(TriFactorWeights a, TriFactorWeights b)
        => Close(a.Lst, b.Lst)
            && Close(a.Ndvi, b.Ndvi)
            && Close(a.Isf, b.Isf)
            && Close(a.Svf, b.Svf)
            && Close(a.Solar, b.Solar)
            && Close(a.Bcr, b.Bcr);

    private static bool Close(double? left, double? right)
        => left is { } l && right is { } r && Math.Abs(l - r) <= PipelineValidationTolerances.WeightTotal;
}
