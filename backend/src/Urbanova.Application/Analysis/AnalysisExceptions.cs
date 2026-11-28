namespace Urbanova.Application.Analysis;

/// <summary>
/// Analysis failures. Api maps: NOT_FOUND → 404, FORBIDDEN → 403,
/// INVALID_FILE / GEOMETRY_EXTRACTION_FAILED / UNSUPPORTED_ANALYSIS_TYPE → 422, ANALYSIS_FAILED → 500.
/// Incomplete results are never returned as valid (PRD §19).
/// </summary>
public sealed class AnalysisException : Exception
{
    public string ErrorCode { get; }

    public AnalysisException(string errorCode, string message)
        : base(message)
    {
        ErrorCode = errorCode;
    }

    /// <summary>Preserves the causal chain when mapping a lower-level failure.</summary>
    public AnalysisException(string errorCode, string message, Exception inner)
        : base(message, inner)
    {
        ErrorCode = errorCode;
    }

    public static AnalysisException NotFound(string what, Guid id) =>
        new("NOT_FOUND", $"{what} '{id}' was not found.");

    public static AnalysisException Forbidden() =>
        new("FORBIDDEN", "You do not have access to this analysis.");

    public static AnalysisException InvalidFile(string detail) =>
        new("INVALID_FILE", $"Analysis input is not usable: {detail}");

    public static AnalysisException GeometryFailed(IReadOnlyList<string> errors) =>
        new("GEOMETRY_EXTRACTION_FAILED",
            $"Geometry extraction failed; analysis stopped: {string.Join("; ", errors)}");

    public static AnalysisException Failed(string detail, Exception? inner = null) =>
        inner is null
            ? new("ANALYSIS_FAILED", $"Analysis failed and no result was stored: {detail}")
            : new("ANALYSIS_FAILED", $"Analysis failed and no result was stored: {detail}", inner);

    public static AnalysisException UnsupportedAnalysisType(string type) =>
        new("UNSUPPORTED_ANALYSIS_TYPE", $"Analysis type '{type}' is not enabled for the Phase 1 MVP.");

    public static AnalysisException UnapprovedClusteringMethod(string method) =>
        new("UNAPPROVED_CLUSTERING_METHOD",
            $"Clustering method '{method}' is unapproved or has an unresolved discrepancy. Approved method is 'Adjacency-UnionFind-v1'.");

    public static AnalysisException InvalidParameter(string param, string reason) =>
        new("INVALID_ANALYSIS_PARAMETER", $"Invalid analysis parameter '{param}': {reason}");

    public static AnalysisException InvalidThresholds(string reason) =>
        new("INVALID_CLASSIFICATION_THRESHOLDS", $"Classification threshold configuration is invalid or unapproved: {reason}");

    public static AnalysisException IncompatibleUnitsOrCrs(string reason) =>
        new("INCOMPATIBLE_UNITS_OR_CRS", $"Input units or coordinate reference system incompatible: {reason}");

    public static AnalysisException ReadinessFailed(IReadOnlyList<string> errors) =>
        new("ANALYSIS_READINESS_FAILED", $"Analysis readiness validation failed: {string.Join("; ", errors)}");
}
