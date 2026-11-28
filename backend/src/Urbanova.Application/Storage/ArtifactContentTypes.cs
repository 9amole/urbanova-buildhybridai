namespace Urbanova.Application.Storage;

/// <summary>
/// Content-type policy for artifact writes. The caller-supplied value is normalized (parameters
/// such as <c>charset</c> are dropped, case is folded) and matched against an allow-list.
/// The list may use an exact type or a subtype wildcard such as <c>image/*</c>; an allow-all
/// <c>*/*</c> entry is deliberately rejected by the options validator.
/// </summary>
public static class ArtifactContentTypes
{
    private const string TokenCharacters = "!#$%&'*+-.^_`|~";

    /// <summary>
    /// Conservative defaults covering the artifact families in scope (analysis JSON, reports,
    /// generated text/data, OCR text, images and exported documents). Operators extend or
    /// narrow this list through <c>ArtifactStorage:AllowedContentTypes</c>.
    /// </summary>
    public static IReadOnlyList<string> DefaultAllowed { get; } =
    [
        "application/geo+json",
        "application/json",
        "application/pdf",
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        "image/jpeg",
        "image/png",
        "image/tiff",
        "image/webp",
        "text/csv",
        "text/html",
        "text/plain",
    ];

    /// <summary>Normalizes a concrete media type and rejects wildcards.</summary>
    public static bool TryNormalize(string? value, out string normalized) =>
        TryNormalizeCore(value, allowWildcardSubtype: false, out normalized);

    /// <summary>Normalizes an allow-list entry; a subtype wildcard is the only wildcard allowed.</summary>
    public static bool TryNormalizePattern(string? value, out string normalized) =>
        TryNormalizeCore(value, allowWildcardSubtype: true, out normalized);

    /// <summary>Exact match or a <c>type/*</c> pattern; <paramref name="contentType"/> is normalized.</summary>
    public static bool IsAllowed(string contentType, IEnumerable<string> allowedPatterns)
    {
        ArgumentNullException.ThrowIfNull(allowedPatterns);

        foreach (var pattern in allowedPatterns)
        {
            if (!TryNormalizePattern(pattern, out var normalizedPattern))
                continue;

            if (string.Equals(normalizedPattern, contentType, StringComparison.Ordinal))
                return true;

            if (normalizedPattern.EndsWith("/*", StringComparison.Ordinal)
                && contentType.StartsWith(normalizedPattern[..^1], StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryNormalizeCore(string? value, bool allowWildcardSubtype, out string normalized)
    {
        normalized = string.Empty;

        if (string.IsNullOrWhiteSpace(value) || value.Length > 255)
            return false;

        var parameterStart = value.IndexOf(';');
        var mediaType = (parameterStart >= 0 ? value[..parameterStart] : value).Trim();
        if (mediaType.Length is 0 or > 127)
            return false;
        if (mediaType.Any(char.IsControl) || mediaType.Any(char.IsWhiteSpace))
            return false;

        var slash = mediaType.IndexOf('/');
        if (slash <= 0 || slash == mediaType.Length - 1)
            return false;
        if (mediaType.IndexOf('/', slash + 1) >= 0)
            return false;

        var type = mediaType[..slash].ToLowerInvariant();
        var subtype = mediaType[(slash + 1)..].ToLowerInvariant();

        if (!IsToken(type) || type.Contains('*'))
            return false;

        if (subtype == "*")
        {
            if (!allowWildcardSubtype)
                return false;
        }
        else if (!IsToken(subtype) || subtype.Contains('*'))
        {
            return false;
        }

        normalized = $"{type}/{subtype}";
        return true;
    }

    private static bool IsToken(string value) =>
        value.Length > 0
        && value.All(character =>
            char.IsAsciiLetterOrDigit(character)
            || TokenCharacters.Contains(character));
}
