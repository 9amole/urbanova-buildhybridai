namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Stable validation error codes for pipeline responses. Codes are part of the internal
/// contract between the Application validator and future callers (job worker / adapter);
/// they must not change silently.
/// </summary>
public static class PipelineValidationCodes
{
    /// <summary>Payload could not be parsed as a schema 2.0 response (malformed JSON, wrong known-field type, unknown enum name).</summary>
    public const string JsonInvalid = "PIPELINE_JSON_INVALID";

    /// <summary>`_schema.version` is missing or is not a supported schema version.</summary>
    public const string SchemaVersionUnsupported = "PIPELINE_SCHEMA_VERSION_UNSUPPORTED";

    /// <summary>The `_schema` block or one of the nine mandatory domain objects is missing.</summary>
    public const string SectionMissing = "PIPELINE_SECTION_MISSING";

    /// <summary>A required field is missing, null or blank. The value is never defaulted.</summary>
    public const string FieldRequired = "PIPELINE_FIELD_REQUIRED";

    /// <summary>A present field has an invalid value for its documented domain (e.g. non-UTC timestamp, currency other than EGP).</summary>
    public const string FieldInvalid = "PIPELINE_FIELD_INVALID";

    /// <summary>A numeric value is outside its documented range or is not a finite number.</summary>
    public const string ValueOutOfRange = "PIPELINE_VALUE_OUT_OF_RANGE";

    /// <summary>Values are individually valid but inconsistent with each other (min > max, available > total, bands out of order, ...).</summary>
    public const string OrderInvalid = "PIPELINE_ORDER_INVALID";

    /// <summary>An identifier that must be unique is duplicated (zone_id, cluster_id, cluster_rank, intervention rank, scenario + horizon).</summary>
    public const string DuplicateValue = "PIPELINE_DUPLICATE_VALUE";

    /// <summary>A referenced zone or cluster identifier does not resolve to a known identity.</summary>
    public const string UnknownReference = "PIPELINE_UNKNOWN_REFERENCE";

    /// <summary>Counts or monetary amounts do not reconcile with the documented total.</summary>
    public const string TotalMismatch = "PIPELINE_TOTAL_MISMATCH";

    /// <summary>A percentage group does not sum to approximately 100.</summary>
    public const string PercentageMismatch = "PIPELINE_PERCENTAGE_MISMATCH";

    /// <summary>An ROI ratio is inconsistent: missing/zero denominator, or the ratio does not reconcile.</summary>
    public const string RatioInvalid = "PIPELINE_RATIO_INVALID";
}

/// <summary>
/// A single semantic validation finding with a stable code and a dotted JSON path
/// (e.g. <c>thermal_risk.zone_scores[2].tri_score</c>). Messages are safe for internal logs:
/// they never contain secrets, stack traces or internal file paths.
/// </summary>
public sealed record PipelineValidationError(string Code, string FieldPath, string Message);

/// <summary>
/// Structured, multi-error validation result for a pipeline response. An invalid response must
/// never be partially applied: future callers fail the job, create no projections and keep the
/// raw payload for diagnostics (see backend/docs/pipeline-integration-status.md).
/// </summary>
public sealed class PipelineValidationResult
{
    public static PipelineValidationResult Success { get; } = new([]);

    public PipelineValidationResult(IReadOnlyList<PipelineValidationError> errors)
        => Errors = errors ?? throw new ArgumentNullException(nameof(errors));

    public IReadOnlyList<PipelineValidationError> Errors { get; }

    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Centralized numeric tolerances used by <see cref="PipelineResponseValidator"/>. Every
/// tolerance is explicitly named and justified here; none is a scattered magic epsilon, and
/// none is wide enough to let real inconsistencies pass unnoticed.
/// </summary>
public static class PipelineValidationTolerances
{
    /// <summary>
    /// Percentage groups (3-6 rows printed at 0.1 pp precision) can drift by roughly
    /// 0.05 pp per row after rounding; 1.0 pp absorbs that accumulated rounding while a
    /// real miscomputed group (off by whole percentage points) still fails.
    /// </summary>
    public const double PercentageTotal = 1.0;

    /// <summary>
    /// Monetary totals are integer EGP in the contract; 1 EGP absorbs float/format noise only.
    /// </summary>
    public const double MonetaryAbsoluteEgp = 1.0;

    /// <summary>
    /// Relative tolerance for derived monetary values (per-row products, ROI ratios) that are
    /// printed with limited precision. Note: the contract example's cost_per_tri_point_egp
    /// (1,816,895) differs from total_cost_egp / |tri_points_reduced| (1,816,502.46) by ~0.022%;
    /// this tolerance accepts that documented rounding instead of normalizing it silently.
    /// </summary>
    public const double MonetaryDerivedRelative = 0.001;

    /// <summary>
    /// area_ha is printed at 2-decimal precision (max 0.005 ha of rounding); 0.01 ha (100 m²)
    /// absorbs the unit-conversion rounding of area_m2 / 10,000.
    /// </summary>
    public const double AreaConversionHa = 0.01;

    /// <summary>
    /// Floating-point tolerance for TRI values at the documented [0, 1] boundaries and for
    /// TRI weight comparisons elsewhere in the validator.
    /// </summary>
    public const double TriValue = 1e-6;

    /// <summary>
    /// TRI factor weights are documented constants summing exactly to 1.0; 0.01 (1 pp) absorbs
    /// rounding if a pipeline ever emits recomputed weights, while drift beyond that fails.
    /// </summary>
    public const double WeightTotal = 0.01;
}
