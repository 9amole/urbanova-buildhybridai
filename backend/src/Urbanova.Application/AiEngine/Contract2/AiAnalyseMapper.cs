using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Urbanova.Application.AiEngine.Contract2;

/// <summary>
/// Deterministic pure mapper from approved .NET/internal <see cref="AiAnalyseMappingInput"/> into the private
/// Contract 2.0 <see cref="AiAnalyseEnvelope"/>. No Infrastructure, no network, no storage, no clock, no environment,
/// no randomness. Stable output for equivalent inputs. Fails closed on any missing required AI input, invalid
/// identifier, tenant/job mismatch, non-finite number, out-of-range value, exceeded bound, or claimed-prefix
/// mismatch. Does not reuse the public <c>PipelineAnalysisRequest</c> or legacy <c>PythonAnalysisPipelineRequest</c>.
/// Constructs a fresh transport envelope; it does not deserialize a pinned upstream request and return it.
/// </summary>
internal static class AiAnalyseMapper
{
    private static readonly Regex TenantRegex = new(AiContract2.TenantIdPattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex RequestIdRegex = new(AiContract2.RequestIdPattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex DesignIdRegex = new(AiContract2.DesignIdPattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public static AiAnalyseEnvelope Map(AiAnalyseMappingInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var tenantId = RequireTenantId(input.TenantId);
        var jobId = RequireJobId(input.JobId);
        var requestId = RequireRequestId(input.RequestId);

        var jobIdCanonical = jobId.ToString("D", CultureInfo.InvariantCulture).ToLowerInvariant();
        var outputPrefix = string.Format(CultureInfo.InvariantCulture, AiContract2.OutputPrefixFormat, tenantId, jobIdCanonical);

        if (input.OutputPrefixClaim is { } claim)
        {
            if (!string.Equals(claim, outputPrefix, StringComparison.Ordinal))
            {
                throw new AiAnalyseMappingException(
                    "Output prefix claim does not match the computed private workspace prefix 'tenants/{tenant_id}/jobs/{job_id}' " +
                    "(tenant/job mismatch or invalid form).");
            }
        }

        var site = MapSite(input.Site ?? throw Missing("site"));
        var objectives = MapObjectives(input.Objectives);
        var designs = MapDesigns(input.Designs);
        var rules = MapRules(input.Rules ?? new AiContractRules());
        var rates = MapRates(input.Rates ?? []);
        var settings = MapSettings(input.Settings);
        var compare = MapCompare(input.Compare, designs);

        return new AiAnalyseEnvelope
        {
            JobId = jobIdCanonical,
            TenantId = tenantId,
            OutputPrefix = outputPrefix,
            Request = new AiContractAnalysisRequest
            {
                ContractVersion = AiContract2.ContractVersion,
                RequestId = requestId,
                Site = site,
                Objectives = objectives,
                Designs = designs,
                Rules = rules,
                Rates = rates,
                Settings = settings,
                Compare = compare,
            },
        };
    }

    // ------------------------------------------------------------------ server-owned orchestration context
    private static string RequireTenantId(string? tenantId)
    {
        if (string.IsNullOrEmpty(tenantId))
        {
            throw Missing("tenant_id");
        }

        if (!TenantRegex.IsMatch(tenantId))
        {
            throw new AiAnalyseMappingException("tenant_id is invalid; must match ^[A-Za-z0-9_-]{1,64}$.");
        }

        return tenantId;
    }

    private static Guid RequireJobId(Guid jobId)
    {
        if (jobId == Guid.Empty)
        {
            throw new AiAnalyseMappingException("job_id is invalid; a non-empty GUID is required.");
        }

        return jobId;
    }

    public static string RequireRequestId(string? requestId)
    {
        if (string.IsNullOrEmpty(requestId))
        {
            throw Missing("request_id");
        }

        if (requestId.Length > AiContract2.MaxRequestIdLength || !RequestIdRegex.IsMatch(requestId))
        {
            throw new AiAnalyseMappingException(
                "request_id (X-Request-Id) is invalid; must be 1-64 chars matching ^[A-Za-z0-9._:-]{1,64}$.");
        }

        return requestId;
    }

    // ------------------------------------------------------------------ scientific inputs
    private static AiContractSite MapSite(AiContractSite site)
    {
        var latitude = RequireFinite(site.Latitude, "site.latitude");
        var longitude = RequireFinite(site.Longitude, "site.longitude");
        if (latitude is < -90 or > 90)
        {
            throw new AiAnalyseMappingException("site.latitude must be between -90 and 90.");
        }

        if (longitude is < -180 or > 180)
        {
            throw new AiAnalyseMappingException("site.longitude must be between -180 and 180.");
        }

        double? verifiedSiteArea = null;
        if (site.VerifiedSiteAreaM2 is { } area)
        {
            verifiedSiteArea = RequireFinite(area, "site.verified_site_area_m2");
            if (verifiedSiteArea <= 0)
            {
                throw new AiAnalyseMappingException("site.verified_site_area_m2 must be > 0; it is never invented.");
            }
        }

        return new AiContractSite
        {
            Latitude = latitude,
            Longitude = longitude,
            Boundary = CloneBoundary(site.Boundary),
            VerifiedSiteAreaM2 = verifiedSiteArea,
            ClimatePeriod = MapClimatePeriod(site.ClimatePeriod),
        };
    }

    private static JsonElement? CloneBoundary(JsonElement? boundary)
    {
        if (boundary is not { } value)
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Undefined)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            throw new AiAnalyseMappingException("site.boundary must be a GeoJSON object (Polygon/MultiPolygon or Feature/FeatureCollection).");
        }

        EnsureFiniteJson(value, "site.boundary");
        return value.Clone();
    }

    private static AiContractClimatePeriod? MapClimatePeriod(AiContractClimatePeriod? period)
    {
        if (period is null)
        {
            return null;
        }

        if (period.StartYear < 1981)
        {
            throw new AiAnalyseMappingException("site.climate_period.start_year must be >= 1981.");
        }

        if (period.EndYear < period.StartYear)
        {
            throw new AiAnalyseMappingException("site.climate_period.end_year must be on or after start_year.");
        }

        // Executable upstream check (urbanova.projects._clean_period): span at most 30 years (end - start <= 29).
        // NOTE recorded conflict: pinned schema text says "at most 30 years after start_year"; executable wins.
        if (period.EndYear - period.StartYear > 29)
        {
            throw new AiAnalyseMappingException("site.climate_period may span at most 30 years (end_year - start_year <= 29).");
        }

        return new AiContractClimatePeriod { StartYear = period.StartYear, EndYear = period.EndYear };
    }

    private static List<AiContractObjective> MapObjectives(IReadOnlyList<AiContractObjective>? objectives)
    {
        if (objectives is null || objectives.Count == 0)
        {
            throw Missing("objectives"); // objective selection is never invented
        }

        if (objectives.Count > AiContract2.MaxObjectives)
        {
            throw new AiAnalyseMappingException($"objectives exceeds the maximum of {AiContract2.MaxObjectives}.");
        }

        // Preserve caller order; stable. (Upstream does not require uniqueness.) Reject undefined enum values.
        foreach (var objective in objectives)
        {
            if (!Enum.IsDefined(objective))
            {
                throw new AiAnalyseMappingException("objective has an invalid value; exact upstream enum strings only.");
            }
        }

        return objectives.ToList();
    }

    private static List<AiContractDesign> MapDesigns(IReadOnlyList<AiContractDesign>? designs)
    {
        if (designs is null || designs.Count == 0)
        {
            return [];
        }

        if (designs.Count > AiContract2.MaxDesigns)
        {
            throw new AiAnalyseMappingException($"designs exceeds the maximum of {AiContract2.MaxDesigns}.");
        }

        var result = new List<AiContractDesign>(designs.Count);
        var baselineCount = 0;
        var ids = new HashSet<string>(StringComparer.Ordinal);

        foreach (var design in designs)
        {
            if (design is null)
            {
                throw new AiAnalyseMappingException("designs must not contain null.");
            }

            var id = design.Id;
            if (string.IsNullOrEmpty(id) || id.Length > 64 || !DesignIdRegex.IsMatch(id))
            {
                throw new AiAnalyseMappingException("design.id is invalid; 1-64 chars matching ^[A-Za-z0-9_.:-]+$.");
            }

            if (!ids.Add(id))
            {
                throw new AiAnalyseMappingException($"design ids must be unique; duplicate '{id}'.");
            }

            if (string.IsNullOrEmpty(design.Name) || design.Name.Length > 160)
            {
                throw new AiAnalyseMappingException("design.name is required (1-160 chars).");
            }

            if (!Enum.IsDefined(design.Kind))
            {
                throw new AiAnalyseMappingException("design.kind has an invalid value; 'baseline' or 'alternative'.");
            }

            if (design.Kind == AiContractDesignKind.Baseline)
            {
                baselineCount++;
            }

            result.Add(new AiContractDesign
            {
                Id = id,
                Name = design.Name,
                Kind = design.Kind,
                Features = CloneFeatures(design.Features, id),
            });
        }

        if (baselineCount > 1)
        {
            throw new AiAnalyseMappingException("at most one design may be the baseline.");
        }

        return result;
    }

    private static JsonElement CloneFeatures(JsonElement features, string designId)
    {
        if (features.ValueKind != JsonValueKind.Object)
        {
            throw new AiAnalyseMappingException($"design '{designId}' features must be a GeoJSON FeatureCollection object.");
        }

        if (!features.TryGetProperty("type", out var type)
            || type.ValueKind != JsonValueKind.String
            || !string.Equals(type.GetString(), "FeatureCollection", StringComparison.Ordinal))
        {
            throw new AiAnalyseMappingException($"design '{designId}' features.type must be 'FeatureCollection'.");
        }

        if (!features.TryGetProperty("features", out var fc) || fc.ValueKind != JsonValueKind.Array)
        {
            throw new AiAnalyseMappingException($"design '{designId}' features.features must be an array.");
        }

        if (fc.GetArrayLength() > AiContract2.MaxFeaturesPerDesign)
        {
            throw new AiAnalyseMappingException($"design '{designId}' exceeds {AiContract2.MaxFeaturesPerDesign} features.");
        }

        EnsureFiniteJson(features, $"design '{designId}' features");
        return features.Clone();
    }

    private static AiContractRules MapRules(AiContractRules rules)
    {
        if (rules.UnverifiedCount < 0)
        {
            throw new AiAnalyseMappingException("rules.unverified_count must be >= 0.");
        }

        var verified = rules.Verified ?? [];
        if (verified.Count > AiContract2.MaxVerifiedRules)
        {
            throw new AiAnalyseMappingException($"rules.verified exceeds the maximum of {AiContract2.MaxVerifiedRules}.");
        }

        var seen = new HashSet<AiContractRuleType>();
        var mapped = new List<AiContractVerifiedRule>(verified.Count);
        foreach (var rule in verified)
        {
            if (rule is null)
            {
                throw new AiAnalyseMappingException("rules.verified must not contain null.");
            }

            if (!Enum.IsDefined(rule.RuleType))
            {
                throw new AiAnalyseMappingException("rule_type has an invalid value; exact upstream enum strings only.");
            }

            if (!seen.Add(rule.RuleType))
            {
                throw new AiAnalyseMappingException($"more than one verified rule of type {RuleTypeWire(rule.RuleType)}; verify exactly one.");
            }

            if (string.IsNullOrEmpty(rule.Source?.Document))
            {
                throw new AiAnalyseMappingException("verified rule source.document is required (never invented).");
            }

            double? value = null;
            if (rule.Value is { } v)
            {
                value = RequireFinite(v, "rule.value");
            }

            mapped.Add(new AiContractVerifiedRule
            {
                Id = string.IsNullOrEmpty(rule.Id) ? null : rule.Id,
                RuleType = rule.RuleType,
                Value = value,
                ValueText = rule.ValueText,
                Source = new AiContractRuleSource
                {
                    Document = rule.Source!.Document,
                    Page = rule.Source.Page is { } page ? (page < 1 ? throw new AiAnalyseMappingException("rule source.page must be >= 1.") : page) : null,
                    Text = rule.Source.Text,
                },
            });
        }

        var conflicting = rules.ConflictingPlotAreasM2 ?? [];
        if (conflicting.Count > AiContract2.MaxConflictingPlotAreas)
        {
            throw new AiAnalyseMappingException($"rules.conflicting_plot_areas_m2 exceeds {AiContract2.MaxConflictingPlotAreas}.");
        }

        return new AiContractRules
        {
            Verified = mapped,
            UnverifiedCount = rules.UnverifiedCount,
            ConflictingPlotAreasM2 = conflicting.Select(v => RequireFinite(v, "rules.conflicting_plot_areas_m2")).ToList(),
        };
    }

    private static List<AiContractRate> MapRates(IReadOnlyList<AiContractRate> rates)
    {
        if (rates.Count > AiContract2.MaxRates)
        {
            throw new AiAnalyseMappingException($"rates exceeds the maximum of {AiContract2.MaxRates}.");
        }

        var result = new List<AiContractRate>(rates.Count);
        foreach (var rate in rates)
        {
            if (rate is null)
            {
                throw new AiAnalyseMappingException("rates must not contain null.");
            }

            if (!Enum.IsDefined(rate.QuantityType))
            {
                throw new AiAnalyseMappingException("rate.quantity_type has an invalid value; exact upstream enum strings only.");
            }

            var value = RequireFinite(rate.Rate, "rate.rate");
            if (value < 0)
            {
                throw new AiAnalyseMappingException("rate.rate must be >= 0.");
            }

            if (string.IsNullOrEmpty(rate.Unit))
            {
                throw new AiAnalyseMappingException("rate.unit is required.");
            }

            if (string.IsNullOrEmpty(rate.Currency) || rate.Currency.Length != 3)
            {
                throw new AiAnalyseMappingException("rate.currency must be exactly 3 characters.");
            }

            if (string.IsNullOrEmpty(rate.PriceDate))
            {
                throw new AiAnalyseMappingException("rate.price_date is required (YYYY-MM-DD); never invented.");
            }

            if (string.IsNullOrEmpty(rate.Source))
            {
                throw new AiAnalyseMappingException("rate.source is required; rates are never invented.");
            }

            double? maintenance = null;
            if (rate.MaintenancePerYear is { } m)
            {
                maintenance = RequireFinite(m, "rate.maintenance_per_year");
                if (maintenance < 0)
                {
                    throw new AiAnalyseMappingException("rate.maintenance_per_year must be >= 0.");
                }
            }

            result.Add(new AiContractRate
            {
                Id = string.IsNullOrEmpty(rate.Id) ? null : rate.Id,
                QuantityType = rate.QuantityType,
                Unit = rate.Unit,
                Rate = value,
                Currency = rate.Currency,
                PriceDate = rate.PriceDate,
                Source = rate.Source,
                Region = rate.Region,
                MaintenancePerYear = maintenance,
            });
        }

        return result;
    }

    private static AiContractSettings? MapSettings(AiContractSettings? settings)
    {
        if (settings is null)
        {
            return null; // absent: nothing invented
        }

        RequireFiniteOptional(settings.ContextBufferM, "settings.context_buffer_m");
        RequireFiniteOptional(settings.LstBufferM, "settings.lst_buffer_m");
        RequireFiniteOptional(settings.NdviBufferM, "settings.ndvi_buffer_m");
        RequireFiniteOptional(settings.MaxSceneCloudPct, "settings.max_scene_cloud_pct");
        RequireFiniteOptional(settings.MinValidSiteFraction, "settings.min_valid_site_fraction");
        RequireFiniteOptional(settings.BudgetAmount, "settings.budget_amount");
        if (settings.BudgetAmount is <= 0)
        {
            throw new AiAnalyseMappingException("settings.budget_amount must be > 0.");
        }

        if (settings.BudgetAmount is not null && string.IsNullOrEmpty(settings.BudgetCurrency))
        {
            throw new AiAnalyseMappingException("settings.budget_amount requires settings.budget_currency.");
        }

        if (settings.BudgetCurrency is { } bc && bc.Length != 3)
        {
            throw new AiAnalyseMappingException("settings.budget_currency must be exactly 3 characters.");
        }

        if (settings.Modules is { } modules)
        {
            foreach (var m in modules)
            {
                if (!Enum.IsDefined(m))
                {
                    throw new AiAnalyseMappingException("settings.modules contains an invalid value; exact upstream module names only.");
                }
            }
        }

        // hot_months 1-12 upstream
        if (settings.HotMonths is { } hot)
        {
            foreach (var m in hot)
            {
                if (m is < 1 or > 12)
                {
                    throw new AiAnalyseMappingException("settings.hot_months entries must be 1-12.");
                }
            }
        }

        return new AiContractSettings
        {
            Modules = settings.Modules is null ? null : settings.Modules.ToList(),
            HotMonths = settings.HotMonths is null ? null : settings.HotMonths.ToList(),
            SolarDate = settings.SolarDate,
            ContextBufferM = settings.ContextBufferM,
            LstBufferM = settings.LstBufferM,
            NdviBufferM = settings.NdviBufferM,
            SatelliteYears = settings.SatelliteYears,
            LstMaxScenes = settings.LstMaxScenes,
            NdviMaxScenes = settings.NdviMaxScenes,
            NdviLookbackDays = settings.NdviLookbackDays,
            MaxSceneCloudPct = settings.MaxSceneCloudPct,
            MinValidSiteFraction = settings.MinValidSiteFraction,
            LstDownscale = settings.LstDownscale,
            OptimisedPlacement = settings.OptimisedPlacement,
            BudgetAmount = settings.BudgetAmount,
            BudgetCurrency = settings.BudgetCurrency,
        };
    }

    private static AiContractCompareRequest? MapCompare(AiContractCompareRequest? compare, List<AiContractDesign> designs)
    {
        if (compare is null)
        {
            return null;
        }

        if (string.IsNullOrEmpty(compare.BaselineId))
        {
            throw new AiAnalyseMappingException("compare.baseline_id is required.");
        }

        var alternativeIds = compare.AlternativeIds ?? [];
        if (alternativeIds.Count is < 1 or > AiContract2.MaxCompareAlternatives)
        {
            throw new AiAnalyseMappingException($"compare.alternative_ids must have 1-{AiContract2.MaxCompareAlternatives} entries.");
        }

        // Cross-check against designs when designs are supplied (fail closed; no silent dropping).
        if (designs.Count > 0)
        {
            var baseline = designs.FirstOrDefault(d => string.Equals(d.Id, compare.BaselineId, StringComparison.Ordinal));
            if (baseline is null || baseline.Kind != AiContractDesignKind.Baseline)
            {
                throw new AiAnalyseMappingException("compare.baseline_id must name a design whose kind is 'baseline'.");
            }

            var designIds = designs.Select(d => d.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var alt in alternativeIds)
            {
                if (!designIds.Contains(alt))
                {
                    throw new AiAnalyseMappingException($"compare.alternative_ids entry '{alt}' is not a design in this request.");
                }

                var altDesign = designs.First(d => string.Equals(d.Id, alt, StringComparison.Ordinal));
                if (altDesign.Kind != AiContractDesignKind.Alternative)
                {
                    throw new AiAnalyseMappingException($"compare.alternative_ids entry '{alt}' must name a design whose kind is 'alternative'.");
                }
            }
        }

        List<AiContractCriterion>? criteria = null;
        if (compare.Criteria is { } rawCriteria)
        {
            if (rawCriteria.Count > AiContract2.MaxCompareCriteria)
            {
                throw new AiAnalyseMappingException($"compare.criteria exceeds {AiContract2.MaxCompareCriteria}.");
            }

            criteria = rawCriteria.Select(c =>
            {
                if (string.IsNullOrEmpty(c.Metric))
                {
                    throw new AiAnalyseMappingException("compare criterion metric is required.");
                }

                var weight = RequireFinite(c.Weight, "compare criterion weight");
                if (weight <= 0)
                {
                    throw new AiAnalyseMappingException("compare criterion weight must be > 0.");
                }

                return new AiContractCriterion { Metric = c.Metric, Weight = weight };
            }).ToList();
        }

        double? budgetAmount = null;
        if (compare.BudgetAmount is { } ba)
        {
            budgetAmount = RequireFinite(ba, "compare.budget_amount");
            if (budgetAmount <= 0)
            {
                throw new AiAnalyseMappingException("compare.budget_amount must be > 0.");
            }

            if (string.IsNullOrEmpty(compare.BudgetCurrency))
            {
                throw new AiAnalyseMappingException("compare.budget_amount requires compare.budget_currency.");
            }
        }

        if (compare.BudgetCurrency is { } cc && cc.Length != 3)
        {
            throw new AiAnalyseMappingException("compare.budget_currency must be exactly 3 characters.");
        }

        return new AiContractCompareRequest
        {
            BaselineId = compare.BaselineId,
            AlternativeIds = alternativeIds.ToList(),
            Criteria = criteria,
            BudgetAmount = budgetAmount,
            BudgetCurrency = compare.BudgetCurrency,
        };
    }

    // ------------------------------------------------------------------ helpers
    private static AiAnalyseMappingException Missing(string field) =>
        new($"Required Contract 2.0 input '{field}' is absent; E3 fails closed and never invents a default.");

    private static double RequireFinite(double value, string field)
    {
        if (!double.IsFinite(value))
        {
            throw new AiAnalyseMappingException($"{field} must be a finite number; NaN/Infinity rejected.");
        }

        return value;
    }

    private static void RequireFiniteOptional(double? value, string field)
    {
        if (value is { } v)
        {
            RequireFinite(v, field);
        }
    }

    private static void EnsureFiniteJson(JsonElement element, string field)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Number:
                if (!element.TryGetDouble(out var d) || !double.IsFinite(d))
                {
                    throw new AiAnalyseMappingException($"{field} contains a non-finite number; NaN/Infinity rejected.");
                }

                break;
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    EnsureFiniteJson(property.Value, field);
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    EnsureFiniteJson(item, field);
                }

                break;
        }
    }

    private static string RuleTypeWire(AiContractRuleType ruleType) => ruleType switch
    {
        AiContractRuleType.MaxBuildingCoveragePct => "max_building_coverage_pct",
        AiContractRuleType.MaxHeightM => "max_height_m",
        AiContractRuleType.MaxFloors => "max_floors",
        AiContractRuleType.MinSetbackM => "min_setback_m",
        AiContractRuleType.MinGreenSpacePct => "min_green_space_pct",
        AiContractRuleType.MinOpenSpacePct => "min_open_space_pct",
        AiContractRuleType.MaxFar => "max_far",
        AiContractRuleType.PlotAreaM2 => "plot_area_m2",
        AiContractRuleType.PermittedLandUse => "permitted_land_use",
        AiContractRuleType.ParkingRequirement => "parking_requirement",
        _ => ruleType.ToString(),
    };
}
