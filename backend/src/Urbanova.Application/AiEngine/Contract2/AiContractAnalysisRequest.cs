using System.Text.Json;
using System.Text.Json.Serialization;

namespace Urbanova.Application.AiEngine.Contract2;

/// <summary>
/// Private Contract 2.0 <c>AnalyseRequest</c> envelope (upstream <c>urbanova.service.models.AnalyseRequest</c>,
/// strict <c>extra="forbid"</c>). Exact snake_case wire names. Contains no credential, no HttpClient, no ASP.NET,
/// no Python type and no binary artifact content. <see cref="OutputPrefix"/> is the private AI workspace prefix
/// <c>tenants/{tenant_id}/jobs/{job_id}</c>, NOT the B5 canonical artifact key; E3 writes no artifacts.
/// </summary>
internal sealed class AiAnalyseEnvelope
{
    [JsonRequired]
    [JsonPropertyName("job_id")]
    public string JobId { get; set; } = string.Empty; // upstream UUID; canonical lowercase hyphenated form

    [JsonRequired]
    [JsonPropertyName("tenant_id")]
    public string TenantId { get; set; } = string.Empty;

    [JsonRequired]
    [JsonPropertyName("output_prefix")]
    public string OutputPrefix { get; set; } = string.Empty;

    [JsonRequired]
    [JsonPropertyName("request")]
    public AiContractAnalysisRequest Request { get; set; } = new();
}

/// <summary>
/// Private Contract 2.0 <c>AnalysisRequest</c> (upstream <c>urbanova.engine.contract.AnalysisRequest</c>, strict).
/// <c>contract_version</c> is always emitted as <c>"2.0"</c>; <c>site</c> is required; everything else is optional
/// upstream and omitted when null. E3 never invents values: absent optional members stay absent.
/// </summary>
internal sealed class AiContractAnalysisRequest
{
    [JsonRequired]
    [JsonPropertyName("contract_version")]
    public string ContractVersion { get; set; } = AiContract2.ContractVersion;

    /// <summary>Caller correlation id (E3 = the submitted X-Request-Id authority); echoed upstream; max 64. Always set by E3.</summary>
    [JsonPropertyName("request_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RequestId { get; set; }

    [JsonRequired]
    [JsonPropertyName("site")]
    public AiContractSite Site { get; set; } = new();

    /// <summary>Objective selection; E3 does not invent defaults - it must be explicitly supplied. Bounded.</summary>
    [JsonPropertyName("objectives")]
    public List<AiContractObjective> Objectives { get; set; } = [];

    /// <summary>0..6 designs; 0 = site-only analysis. Bounded.</summary>
    [JsonPropertyName("designs")]
    public List<AiContractDesign> Designs { get; set; } = [];

    [JsonPropertyName("rules")]
    public AiContractRules Rules { get; set; } = new();

    /// <summary>Rates; never invented by E3. Bounded.</summary>
    [JsonPropertyName("rates")]
    public List<AiContractRate> Rates { get; set; } = [];

    /// <summary>Optional settings; absent members are not sent. E3 sends nothing it does not own.</summary>
    [JsonPropertyName("settings")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AiContractSettings? Settings { get; set; }

    [JsonPropertyName("compare")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AiContractCompareRequest? Compare { get; set; }
}

/// <summary>Upstream <c>Site</c> (strict). Latitude/longitude required and range-checked; optional members omitted when null.</summary>
internal sealed class AiContractSite
{
    [JsonRequired]
    [JsonPropertyName("latitude")]
    public double Latitude { get; set; }

    [JsonRequired]
    [JsonPropertyName("longitude")]
    public double Longitude { get; set; }

    /// <summary>GeoJSON Polygon/MultiPolygon or Feature/FeatureCollection holding one (WGS 84); open object; preserved verbatim.</summary>
    [JsonPropertyName("boundary")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Boundary { get; set; }

    /// <summary>Plot area from a verified planning document; &gt; 0; never invented.</summary>
    [JsonPropertyName("verified_site_area_m2")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? VerifiedSiteAreaM2 { get; set; }

    [JsonPropertyName("climate_period")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AiContractClimatePeriod? ClimatePeriod { get; set; }
}

/// <summary>Upstream <c>ClimatePeriod</c> (strict): start_year &gt;= 1981; end_year &gt;= start_year; span at most 30 years (executable check).</summary>
internal sealed class AiContractClimatePeriod
{
    [JsonRequired]
    [JsonPropertyName("start_year")]
    public int StartYear { get; set; }

    [JsonRequired]
    [JsonPropertyName("end_year")]
    public int EndYear { get; set; }
}

/// <summary>Upstream <c>Design</c> (strict). Features = GeoJSON FeatureCollection (open object); bounded.</summary>
internal sealed class AiContractDesign
{
    [JsonRequired]
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonRequired]
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonRequired]
    [JsonPropertyName("kind")]
    public AiContractDesignKind Kind { get; set; }

    /// <summary>GeoJSON FeatureCollection in WGS 84; preserved verbatim; not re-typed by E3.</summary>
    [JsonRequired]
    [JsonPropertyName("features")]
    public JsonElement Features { get; set; }
}

/// <summary>Upstream <c>Rules</c> (strict).</summary>
internal sealed class AiContractRules
{
    /// <summary>Only user-verified rules are applied; at most one per rule_type; bounded. E3 never invents rules.</summary>
    [JsonPropertyName("verified")]
    public List<AiContractVerifiedRule> Verified { get; set; } = [];

    [JsonPropertyName("unverified_count")]
    public int UnverifiedCount { get; set; }

    /// <summary>Conflicting stated plot areas; &gt;= 0 values; bounded.</summary>
    [JsonPropertyName("conflicting_plot_areas_m2")]
    public List<double> ConflictingPlotAreasM2 { get; set; } = [];
}

/// <summary>Upstream <c>VerifiedRule</c> (strict).</summary>
internal sealed class AiContractVerifiedRule
{
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; set; }

    [JsonRequired]
    [JsonPropertyName("rule_type")]
    public AiContractRuleType RuleType { get; set; }

    /// <summary>Numeric limit (required for numeric rule types); finite; never invented.</summary>
    [JsonPropertyName("value")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Value { get; set; }

    [JsonPropertyName("value_text")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ValueText { get; set; }

    [JsonRequired]
    [JsonPropertyName("source")]
    public AiContractRuleSource Source { get; set; } = new();
}

/// <summary>Upstream <c>RuleSource</c> (strict).</summary>
internal sealed class AiContractRuleSource
{
    [JsonRequired]
    [JsonPropertyName("document")]
    public string Document { get; set; } = string.Empty;

    [JsonPropertyName("page")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Page { get; set; }

    [JsonPropertyName("text")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Text { get; set; }
}

/// <summary>Upstream <c>Rate</c> (strict). Rates are never invented; currency 3 chars; rate &gt;= 0; price_date YYYY-MM-DD; source required.</summary>
internal sealed class AiContractRate
{
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; set; }

    [JsonRequired]
    [JsonPropertyName("quantity_type")]
    public AiContractQuantityType QuantityType { get; set; }

    [JsonRequired]
    [JsonPropertyName("unit")]
    public string Unit { get; set; } = string.Empty;

    [JsonRequired]
    [JsonPropertyName("rate")]
    public double Rate { get; set; }

    [JsonRequired]
    [JsonPropertyName("currency")]
    public string Currency { get; set; } = string.Empty;

    [JsonRequired]
    [JsonPropertyName("price_date")]
    public string PriceDate { get; set; } = string.Empty;

    [JsonRequired]
    [JsonPropertyName("source")]
    public string Source { get; set; } = string.Empty;

    [JsonPropertyName("region")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Region { get; set; }

    [JsonPropertyName("maintenance_per_year")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MaintenancePerYear { get; set; }
}

/// <summary>Upstream <c>Settings</c> (strict); every member optional; E3 sends only what it owns. Absent members are not sent.</summary>
internal sealed class AiContractSettings
{
    [JsonPropertyName("modules")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<AiContractModuleName>? Modules { get; set; }

    [JsonPropertyName("hot_months")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<int>? HotMonths { get; set; }

    [JsonPropertyName("solar_date")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SolarDate { get; set; }

    [JsonPropertyName("context_buffer_m")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ContextBufferM { get; set; }

    [JsonPropertyName("lst_buffer_m")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? LstBufferM { get; set; }

    [JsonPropertyName("ndvi_buffer_m")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? NdviBufferM { get; set; }

    [JsonPropertyName("satellite_years")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? SatelliteYears { get; set; }

    [JsonPropertyName("lst_max_scenes")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? LstMaxScenes { get; set; }

    [JsonPropertyName("ndvi_max_scenes")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? NdviMaxScenes { get; set; }

    [JsonPropertyName("ndvi_lookback_days")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? NdviLookbackDays { get; set; }

    [JsonPropertyName("max_scene_cloud_pct")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MaxSceneCloudPct { get; set; }

    [JsonPropertyName("min_valid_site_fraction")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MinValidSiteFraction { get; set; }

    [JsonPropertyName("lst_downscale")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? LstDownscale { get; set; }

    [JsonPropertyName("optimised_placement")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? OptimisedPlacement { get; set; }

    [JsonPropertyName("budget_amount")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? BudgetAmount { get; set; }

    [JsonPropertyName("budget_currency")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BudgetCurrency { get; set; }
}

/// <summary>Upstream <c>CompareRequest</c> (strict).</summary>
internal sealed class AiContractCompareRequest
{
    [JsonRequired]
    [JsonPropertyName("baseline_id")]
    public string BaselineId { get; set; } = string.Empty;

    [JsonRequired]
    [JsonPropertyName("alternative_ids")]
    public List<string> AlternativeIds { get; set; } = []; // 1..5

    [JsonPropertyName("criteria")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<AiContractCriterion>? Criteria { get; set; }

    [JsonPropertyName("budget_amount")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? BudgetAmount { get; set; }

    [JsonPropertyName("budget_currency")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BudgetCurrency { get; set; }
}

/// <summary>Upstream <c>Criterion</c> (strict): metric + weight &gt; 0.</summary>
internal sealed class AiContractCriterion
{
    [JsonRequired]
    [JsonPropertyName("metric")]
    public string Metric { get; set; } = string.Empty;

    [JsonRequired]
    [JsonPropertyName("weight")]
    public double Weight { get; set; }
}
