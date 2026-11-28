namespace Urbanova.Application.AiEngine.Contract2;

/// <summary>
/// Pinned constants of the private AI Engine "Contract 2.0" transport boundary (E3). Evidence:
/// AI SHA 8d428521c5ef418e8e7f5d7bf8880efc2b057dd3 <c>urbanova/service/models.py</c>
/// (<c>AnalyseRequest</c>/<c>AnalyseResponse</c>), <c>urbanova/engine/contract.py</c>
/// (<c>CONTRACT_VERSION = "2.0"</c>), <c>schemas/analysis_request.schema.json</c>,
/// <c>schemas/analysis_result.schema.json</c> and <c>schemas/service_openapi.json</c>.
/// <para>
/// These types are <b>internal</b>: they never enter Domain, never appear in controller actions,
/// never enter public OpenAPI, never reference ASP.NET/HttpClient/EF or Python runtime types and
/// never carry binary artifact content. They are a private transport model, distinct from the
/// public <c>PipelineAnalysisRequest</c>/<c>PipelineAnalysisResponse</c> and from the legacy
/// <c>PythonAnalysisPipelineRequest</c>.
/// </para>
/// </summary>
internal static class AiContract2
{
    /// <summary>The only contract version emitted and accepted by E3 (upstream <c>CONTRACT_VERSION = "2.0"</c>).</summary>
    public const string ContractVersion = "2.0";

    /// <summary>Exact private route (upstream <c>PREFIX + /analyse</c>).</summary>
    public const string AnalyseRoute = "/internal/v2/analyse";

    /// <summary>Correlation header upstream reads (and echoes). Exactly one value.</summary>
    public const string RequestIdHeaderName = "X-Request-Id";

    /// <summary>Service-key header upstream requires on every work route. Exactly one value; never logged.</summary>
    public const string ServiceKeyHeaderName = "X-Service-Key";

    /// <summary>Upstream tenant id pattern <c>^[A-Za-z0-9_-]{1,64}$</c>.</summary>
    public const string TenantIdPattern = @"^[A-Za-z0-9_-]{1,64}$";

    /// <summary>E3 correlation/header safe pattern (a strict superset-compatible match of upstream <c>REQUEST_ID</c>).</summary>
    public const string RequestIdPattern = @"^[A-Za-z0-9._:-]{1,64}$";

    /// <summary>Upstream design id pattern <c>^[A-Za-z0-9_.:-]+$</c> (length 1-64).</summary>
    public const string DesignIdPattern = @"^[A-Za-z0-9_.:-]+$";

    /// <summary>Upstream OutputFile sha256 pattern <c>^[0-9a-f]{64}$</c>.</summary>
    public const string Sha256Pattern = @"^[0-9a-f]{64}$";

    /// <summary>Output prefix (AI workspace only): <c>tenants/{tenant_id}/jobs/{job_id}</c>. NOT the B5 canonical artifact key.</summary>
    public const string OutputPrefixFormat = "tenants/{0}/jobs/{1}";

    /// <summary>Maximum number of designs (upstream <c>designs</c> maxItems 6; at most one baseline + five alternatives).</summary>
    public const int MaxDesigns = 6;

    /// <summary>Maximum number of objectives (the closed upstream objective set has seven members).</summary>
    public const int MaxObjectives = 7;

    /// <summary>Maximum number of verified rules (upstream: at most one per <c>RuleType</c>; ten rule types).</summary>
    public const int MaxVerifiedRules = 10;

    /// <summary>Maximum number of conflicting plot areas.</summary>
    public const int MaxConflictingPlotAreas = 256;

    /// <summary>E3 bound on rates (upstream leaves it open; E3 closes it). Pinned fixtures carry &lt;= 4.</summary>
    public const int MaxRates = 256;

    /// <summary>Maximum number of compare alternatives (upstream min 1 / max 5).</summary>
    public const int MaxCompareAlternatives = 5;

    /// <summary>Maximum number of compare criteria (E3 bound; upstream leaves it open).</summary>
    public const int MaxCompareCriteria = 64;

    /// <summary>Upstream <c>MAX_FEATURES_PER_DESIGN</c> (engine-executable check in mock and live).</summary>
    public const int MaxFeaturesPerDesign = 5_000;

    /// <summary>Maximum JSON nesting depth for the strict private parser.</summary>
    public const int MaxJsonDepth = 64;

    /// <summary>Minimum request id length (non-empty).</summary>
    public const int MinRequestIdLength = 1;

    /// <summary>Maximum request id length (upstream max_length 64 / header bound).</summary>
    public const int MaxRequestIdLength = 64;
}
