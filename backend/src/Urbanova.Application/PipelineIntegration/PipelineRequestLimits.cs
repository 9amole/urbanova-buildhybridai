namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Backend operational limits for the scientific analysis request (BACKEND_API_SPEC.md §1).
/// The byte, depth, coordinate-position and string limits are transport-robustness limits chosen
/// by the Backend. The grid-resolution and analysis-year windows are the approved AI/Data
/// contract ranges, aligned with the Python runner's <c>AnalysisRequestSchema</c> and the
/// integration handoff; they are deliberately tighter than the Python config's permissive
/// <c>cell_size_m &gt; 0</c> constraint.
/// <para>
/// The strict request parser (<c>PipelineRequestJson</c>) and validator enforce these limits;
/// HTTP-side body-size enforcement lives in the API project.
/// </para>
/// </summary>
public static class PipelineRequestLimits
{
    /// <summary>Minimum accepted grid cell size in metres (inclusive).</summary>
    public const double MinGridResolutionM = 10d;

    /// <summary>Maximum accepted grid cell size in metres (inclusive).</summary>
    public const double MaxGridResolutionM = 1000d;

    /// <summary>Minimum accepted analysis year (inclusive).</summary>
    public const int MinAnalysisYear = 2013;

    /// <summary>Maximum accepted analysis year (inclusive).</summary>
    public const int MaxAnalysisYear = 2030;

    /// <summary>Maximum accepted UTF-8 request body size (4 MiB).</summary>
    public const int MaxRequestBodyBytes = 4 * 1024 * 1024;

    /// <summary>Maximum request JSON nesting depth; the root object counts as depth 1.</summary>
    public const int MaxJsonDepth = 64;

    /// <summary>
    /// Maximum number of coordinate positions (longitude/latitude pairs) across the site
    /// geometry. One position is counted per coordinate-position array regardless of ring,
    /// polygon or MultiPolygon nesting.
    /// </summary>
    public const int MaxCoordinatePositions = 200_000;

    /// <summary>Operational string limit for the required Feature property <c>site_id</c> (characters).</summary>
    public const int MaxSiteIdLength = 128;

    /// <summary>Operational string limit for the required Feature property <c>site_name</c> (characters).</summary>
    public const int MaxSiteNameLength = 256;

    /// <summary>Operational string limit for the required Feature property <c>governorate</c> (characters).</summary>
    public const int MaxGovernorateLength = 128;

    /// <summary>Operational string limit for the required Feature property <c>district</c> (characters).</summary>
    public const int MaxDistrictLength = 128;
}
