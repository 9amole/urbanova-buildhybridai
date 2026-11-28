namespace Urbanova.Api.Analysis;

/// <summary>Outcome of parsing the required <c>X-Project-Id</c> header.</summary>
public enum ProjectIdHeaderStatus
{
    /// <summary>Exactly one well-formed, non-empty GUID.</summary>
    Valid = 0,

    /// <summary>The header is absent (or carries no values at all).</summary>
    Missing = 1,

    /// <summary>The header is present but empty, whitespace, multiple, non-GUID or Guid.Empty.</summary>
    Invalid = 2,
}

/// <summary>Parse result for the required <c>X-Project-Id</c> header.</summary>
public readonly record struct ProjectIdHeaderParseResult(ProjectIdHeaderStatus Status, Guid ProjectId)
{
    public static ProjectIdHeaderParseResult Missing { get; } = new(ProjectIdHeaderStatus.Missing, Guid.Empty);

    public static ProjectIdHeaderParseResult Invalid { get; } = new(ProjectIdHeaderStatus.Invalid, Guid.Empty);

    public static ProjectIdHeaderParseResult Valid(Guid projectId) => new(ProjectIdHeaderStatus.Valid, projectId);
}

/// <summary>
/// Parses the required <c>X-Project-Id</c> request header for the run endpoint. The
/// header is the only carrier of the project identifier (there is no body or query fallback), and
/// its raw value is never logged or echoed back: the Api responds with stable coded problems
/// (<c>PROJECT_ID_REQUIRED</c> / <c>PROJECT_ID_INVALID</c>) only.
/// </summary>
public static class ProjectIdHeader
{
    /// <summary>Exact header name (case-insensitive on the wire, as all HTTP headers).</summary>
    public const string HeaderName = "X-Project-Id";

    /// <summary>400: the header is missing entirely.</summary>
    public const string RequiredCode = "PROJECT_ID_REQUIRED";

    /// <summary>400: the header is present but not a single non-empty GUID.</summary>
    public const string InvalidCode = "PROJECT_ID_INVALID";

    /// <summary>
    /// Parses the header: absent → <see cref="ProjectIdHeaderStatus.Missing"/>; anything that is
    /// not exactly one GUID with a non-empty value → <see cref="ProjectIdHeaderStatus.Invalid"/>.
    /// Values are trimmed before <see cref="Guid.TryParse(string, out Guid)"/>.
    /// </summary>
    public static ProjectIdHeaderParseResult Parse(IHeaderDictionary headers)
    {
        ArgumentNullException.ThrowIfNull(headers);

        if (!headers.TryGetValue(HeaderName, out var values) || values.Count == 0)
        {
            return ProjectIdHeaderParseResult.Missing;
        }

        // Multiple header lines (or a comma-split list) are rejected — never first-value-wins.
        if (values.Count != 1)
        {
            return ProjectIdHeaderParseResult.Invalid;
        }

        var raw = values[0];

        if (string.IsNullOrWhiteSpace(raw))
        {
            return ProjectIdHeaderParseResult.Invalid;
        }

        return Guid.TryParse(raw.Trim(), out var projectId) && projectId != Guid.Empty
            ? ProjectIdHeaderParseResult.Valid(projectId)
            : ProjectIdHeaderParseResult.Invalid;
    }
}
