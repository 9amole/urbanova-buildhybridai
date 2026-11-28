namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Stable request-side validation codes for the scientific analysis request
/// (BACKEND_API_SPEC.md §1). Codes are part of the internal contract between the request
/// validator/parser and future callers (endpoint + job worker); they must not change silently
/// and are deliberately separate from the response-side <see cref="PipelineValidationCodes"/>.
/// Only codes actually emitted by this PR are defined here.
/// </summary>
public static class PipelineRequestValidationCodes
{
    /// <summary>The payload is not valid strict JSON (malformed, comments, trailing commas, quoted numbers where numbers are required, or non-finite number literals).</summary>
    public const string JsonInvalid = "PIPELINE_REQUEST_JSON_INVALID";

    /// <summary>The UTF-8 request payload exceeds the Backend operational size limit.</summary>
    public const string TooLarge = "PIPELINE_REQUEST_TOO_LARGE";

    /// <summary>The payload exceeds an operational complexity limit (JSON nesting depth or coordinate-position count). Not a scientific Pipeline limit.</summary>
    public const string TooComplex = "PIPELINE_REQUEST_TOO_COMPLEX";

    /// <summary>The request payload root is not a JSON object.</summary>
    public const string RootInvalid = "PIPELINE_REQUEST_ROOT_INVALID";

    /// <summary>The request contains a root member that is not part of the closed contract.</summary>
    public const string UnknownField = "PIPELINE_REQUEST_UNKNOWN_FIELD";

    /// <summary>A member name is duplicated inside one JSON object (case-sensitive duplicate detection).</summary>
    public const string DuplicateField = "PIPELINE_REQUEST_DUPLICATE_FIELD";

    /// <summary>A required root field has a JSON value of the wrong type (for example a string where a number is required).</summary>
    public const string FieldTypeInvalid = "PIPELINE_REQUEST_FIELD_TYPE_INVALID";

    /// <summary>`site_geojson` is missing from the request.</summary>
    public const string SiteGeoJsonRequired = "PIPELINE_REQUEST_SITE_GEOJSON_REQUIRED";

    /// <summary>`site_geojson` is present but is not a supported GeoJSON Feature / single-Feature FeatureCollection.</summary>
    public const string SiteGeoJsonInvalid = "PIPELINE_REQUEST_SITE_GEOJSON_INVALID";

    /// <summary>A FeatureCollection contains no Features.</summary>
    public const string FeatureCollectionEmpty = "PIPELINE_REQUEST_FEATURE_COLLECTION_EMPTY";

    /// <summary>A FeatureCollection contains more than one Feature; merge/selection semantics are not approved.</summary>
    public const string FeatureCollectionMultipleUnsupported = "PIPELINE_REQUEST_FEATURE_COLLECTION_MULTIPLE_UNSUPPORTED";

    /// <summary>A required Feature property (`site_id`, `site_name`, `governorate`, `district`) is missing.</summary>
    public const string SitePropertyMissing = "PIPELINE_REQUEST_SITE_PROPERTY_MISSING";

    /// <summary>A required Feature property is not a non-empty string within its Backend operational length limit.</summary>
    public const string SitePropertyInvalid = "PIPELINE_REQUEST_SITE_PROPERTY_INVALID";

    /// <summary>The geometry type is not exactly `Polygon` or `MultiPolygon`.</summary>
    public const string UnsupportedGeometryType = "PIPELINE_REQUEST_UNSUPPORTED_GEOMETRY_TYPE";

    /// <summary>Explicit CRS metadata is present; only WGS84 coordinates with no CRS member are supported.</summary>
    public const string UnsupportedCrs = "PIPELINE_REQUEST_UNSUPPORTED_CRS";

    /// <summary>The coordinates member is missing, null, empty or structurally incorrect (nesting, position shape, non-numeric ordinates).</summary>
    public const string CoordinatesInvalid = "PIPELINE_REQUEST_COORDINATES_INVALID";

    /// <summary>A longitude/latitude is not finite or is outside [-180, 180] / [-90, 90].</summary>
    public const string CoordinateOutOfRange = "PIPELINE_REQUEST_COORDINATE_OUT_OF_RANGE";

    /// <summary>A linear ring is not an array, has fewer than four positions, or is not closed.</summary>
    public const string RingInvalid = "PIPELINE_REQUEST_RING_INVALID";

    /// <summary>`grid_resolution_m` is not a finite JSON number in the approved 10-1000 m range.</summary>
    public const string GridResolutionInvalid = "PIPELINE_REQUEST_GRID_RESOLUTION_INVALID";

    /// <summary>`analysis_year` is not a plain integer in the approved 2013-2030 range.</summary>
    public const string AnalysisYearInvalid = "PIPELINE_REQUEST_ANALYSIS_YEAR_INVALID";

    /// <summary>`analysis_month` is not an integer in the inclusive range 1-12.</summary>
    public const string AnalysisMonthInvalid = "PIPELINE_REQUEST_ANALYSIS_MONTH_INVALID";

    /// <summary>`clip_to_boundary` is not a JSON boolean.</summary>
    public const string ClipToBoundaryInvalid = "PIPELINE_REQUEST_CLIP_TO_BOUNDARY_INVALID";

    /// <summary>`data_confidence_override` is non-null; the field is reserved and null-only until authorization semantics are approved.</summary>
    public const string ConfidenceOverrideForbidden = "PIPELINE_REQUEST_CONFIDENCE_OVERRIDE_FORBIDDEN";
}

/// <summary>
/// A single request validation finding with a stable code and a JSONPath-style logical path
/// (for example <c>$.site_geojson.geometry.coordinates[0][1]</c>). Messages are safe: they never
/// contain raw request values, geometry, stack traces or parser internals.
/// </summary>
public sealed record PipelineRequestValidationError(string Code, string FieldPath, string Message);

/// <summary>
/// Structured, deterministic validation result for a submitted request. A valid request yields
/// no errors and the fully typed <see cref="PipelineAnalysisEffectiveRequest"/>; an invalid
/// request yields errors and no effective request (nothing is partially materialized).
/// </summary>
public sealed class PipelineRequestValidationResult
{
    public PipelineRequestValidationResult(
        IReadOnlyList<PipelineRequestValidationError> errors,
        PipelineAnalysisEffectiveRequest? effectiveRequest)
    {
        ArgumentNullException.ThrowIfNull(errors);

        if (effectiveRequest is not null && errors.Count > 0)
        {
            throw new ArgumentException(
                "An effective request cannot accompany validation errors.",
                nameof(effectiveRequest));
        }

        if (effectiveRequest is null && errors.Count == 0)
        {
            throw new ArgumentException(
                "A valid validation result must carry the effective request.",
                nameof(effectiveRequest));
        }

        // Defensive snapshot: the result never retains the caller-owned collection, so later
        // mutations of the source list/array cannot change Errors, IsValid or the result state.
        Errors = Array.AsReadOnly(errors.ToArray());
        EffectiveRequest = effectiveRequest;
    }

    /// <summary>Every finding, in deterministic contract order; a defensive snapshot taken at construction.</summary>
    public IReadOnlyList<PipelineRequestValidationError> Errors { get; }

    /// <summary>The defaulted, fully typed request when validation succeeded; otherwise <c>null</c>.</summary>
    public PipelineAnalysisEffectiveRequest? EffectiveRequest { get; }

    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Result of strict request parsing (<c>PipelineRequestJson</c>), with three mutually exclusive
/// states:
/// <list type="bullet">
/// <item>fatal parser error — nothing was safely constructed (both request models null);</item>
/// <item>JSON parsed but the contract is invalid — the submitted request is present, no effective request;</item>
/// <item>valid request — submitted and effective requests present, no errors.</item>
/// </list>
/// </summary>
public sealed class PipelineRequestParseResult
{
    private PipelineRequestParseResult(
        PipelineAnalysisRequest? submittedRequest,
        PipelineAnalysisEffectiveRequest? effectiveRequest,
        IReadOnlyList<PipelineRequestValidationError> errors)
    {
        SubmittedRequest = submittedRequest;
        EffectiveRequest = effectiveRequest;
        // Defensive snapshot: the factories may receive a caller-owned list/array, and the parse
        // state (IsValid, submitted/effective presence) must stay stable after construction.
        Errors = Array.AsReadOnly(errors.ToArray());
    }

    /// <summary>The captured submitted request; <c>null</c> only for fatal parser errors.</summary>
    public PipelineAnalysisRequest? SubmittedRequest { get; }

    /// <summary>The defaulted effective request; present only when the whole request is valid.</summary>
    public PipelineAnalysisEffectiveRequest? EffectiveRequest { get; }

    /// <summary>Every finding, in deterministic order; empty exactly when the request is valid.</summary>
    public IReadOnlyList<PipelineRequestValidationError> Errors { get; }

    public bool IsValid => Errors.Count == 0;

    /// <summary>Creates the fatal-error result: one primary error, no safely constructed request models.</summary>
    public static PipelineRequestParseResult Fatal(PipelineRequestValidationError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new PipelineRequestParseResult(null, null, [error]);
    }

    /// <summary>Creates the valid result: no errors, submitted and effective requests present.</summary>
    public static PipelineRequestParseResult Valid(
        PipelineAnalysisRequest submittedRequest,
        PipelineAnalysisEffectiveRequest effectiveRequest)
    {
        ArgumentNullException.ThrowIfNull(submittedRequest);
        ArgumentNullException.ThrowIfNull(effectiveRequest);
        return new PipelineRequestParseResult(submittedRequest, effectiveRequest, []);
    }

    /// <summary>Creates the contract-invalid result: submitted request present, no effective request.</summary>
    public static PipelineRequestParseResult Invalid(
        PipelineAnalysisRequest submittedRequest,
        IReadOnlyList<PipelineRequestValidationError> errors)
    {
        ArgumentNullException.ThrowIfNull(submittedRequest);
        ArgumentNullException.ThrowIfNull(errors);

        if (errors.Count == 0)
        {
            throw new ArgumentException(
                "An invalid parse result requires at least one error.",
                nameof(errors));
        }

        return new PipelineRequestParseResult(submittedRequest, null, errors);
    }
}
