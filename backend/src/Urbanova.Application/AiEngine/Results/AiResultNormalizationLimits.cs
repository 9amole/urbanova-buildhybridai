using Urbanova.Application.AiEngine.Contract2;

namespace Urbanova.Application.AiEngine.Results;

/// <summary>
/// In-memory normalization bounds applied after the E3 strict parse. The pinned schema limits are used where they
/// exist (designs 6, objectives 7, comparison alternatives 5, request id 64, sha256 64, JSON depth 64). Where the
/// pinned schema has no limit, a documented .NET safety boundary is used. These bounds exist only to prevent
/// pathological collections or strings after parsing; they are not scientific rules and they never reclassify values.
/// Both pinned fixtures (sample-site and NC-01) pass every bound.
/// </summary>
internal static class AiResultNormalizationLimits
{
    /// <summary>Upstream engine_version is a short package version string. .NET safety boundary.</summary>
    public const int MaxEngineVersionLength = 128;

    /// <summary>Upstream analysis_version is a short method-set label. .NET safety boundary.</summary>
    public const int MaxAnalysisVersionLength = 128;

    /// <summary>Pinned fixtures carry 5 datasets. .NET safety boundary (schema declares no maxItems).</summary>
    public const int MaxDatasetItems = 256;

    /// <summary>Pinned fixtures carry 7 and 11 provider requests. .NET safety boundary.</summary>
    public const int MaxProviderRequestItems = 4096;

    /// <summary>Pinned fixtures carry no top-level warnings. .NET safety boundary.</summary>
    public const int MaxWarningItems = 512;

    /// <summary>Pinned fixtures carry 5 limitations. .NET safety boundary.</summary>
    public const int MaxLimitationItems = 512;

    /// <summary>Longest pinned warning/limitation is well below this. .NET safety boundary; text is not rewritten.</summary>
    public const int MaxTextLength = 4096;

    /// <summary>Pinned fixtures carry 77 and 81 metrics per design. .NET safety boundary.</summary>
    public const int MaxMetricsPerDesign = 1024;

    /// <summary>Pinned fixtures carry up to 103 findings per design. .NET safety boundary.</summary>
    public const int MaxFindingsPerDesign = 4096;

    /// <summary>Pinned fixtures carry 17 recommendations per design. .NET safety boundary.</summary>
    public const int MaxRecommendationsPerDesign = 1024;

    /// <summary>Pinned fixtures carry 8 layers per design. .NET safety boundary.</summary>
    public const int MaxLayersPerDesign = 1024;

    /// <summary>Pinned fixtures carry up to 100 hotspots per design. .NET safety boundary.</summary>
    public const int MaxHotspotsPerDesign = 4096;

    /// <summary>Pinned fixtures carry 2 site-context entries per design. .NET safety boundary.</summary>
    public const int MaxSiteContextPerDesign = 1024;

    /// <summary>Pinned fixtures carry up to 4 design warnings. .NET safety boundary.</summary>
    public const int MaxDesignWarnings = 512;

    /// <summary>Pinned fixtures carry 13 returned files. .NET safety boundary.</summary>
    public const int MaxFileItems = 4096;

    /// <summary>Longest pinned relative path is well below this. .NET safety boundary.</summary>
    public const int MaxPathLength = 512;

    /// <summary>Common filesystem segment bound; no pinned segment approaches it. .NET safety boundary.</summary>
    public const int MaxPathSegmentLength = 255;

    /// <summary>Pinned media types are short bare <c>type/subtype</c> values. .NET safety boundary.</summary>
    public const int MaxMediaTypeLength = 255;

    /// <summary>Upstream emits at most 11 module names. .NET safety boundary.</summary>
    public const int MaxTimingModules = 64;

    /// <summary>Upstream module names are short snake_case labels. .NET safety boundary.</summary>
    public const int MaxTimingNameLength = 64;

    /// <summary>Pinned dataset identifiers are short labels. .NET safety boundary.</summary>
    public const int MaxDatasetIdentifierLength = 256;

    /// <summary>Upstream provider request fields are truncated to 500 characters. .NET safety boundary.</summary>
    public const int MaxProviderFieldLength = 512;

    /// <summary>Upstream comparison rows are one per alternative per metric. .NET safety boundary.</summary>
    public const int MaxComparisonRows = 4096;

    /// <summary>Upstream compare alternatives are bounded at 5 in the request contract.</summary>
    public const int MaxComparisonAlternatives = AiContract2.MaxCompareAlternatives;
}
