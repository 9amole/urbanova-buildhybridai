namespace Urbanova.Application.Auth;

/// <summary>
/// Shape validation and canonicalization for the optional LinkedIn personal-profile URL
/// captured at registration. Only the URL shape is checked — no external request is made,
/// and profile ownership is never verified (the value is a display link, not a claim).
/// </summary>
public static class LinkedInProfileUrl
{
    /// <summary>Maximum accepted length after trimming (DB column: <c>nvarchar(500)</c>).</summary>
    public const int MaxLength = 500;

    private const string LinkedInHost = "linkedin.com";
    private const string LinkedInHostSuffix = ".linkedin.com";
    private const string PersonalProfilePathPrefix = "/in/";

    /// <summary>
    /// Null/empty/whitespace → null (no value); otherwise the canonical HTTPS personal
    /// profile URL (<c>https://&lt;host&gt;/in/&lt;profile&gt;</c>, lowercase scheme/host,
    /// no trailing slash), or null when the value is not a LinkedIn personal profile URL.
    /// The profile slug keeps its original casing.
    /// </summary>
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Trim();
        if (trimmed.Length > MaxLength)
            return null;

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
            return null;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal))
            return null;

        // A canonical personal profile URL carries no credentials, port, query or fragment.
        // Uri.Query/Uri.Fragment are empty for a bare delimiter, so reject the delimiters in
        // the original trimmed value as well; an empty user-info marker is also rejected here.
        var authorityStart = trimmed.IndexOf("://", StringComparison.Ordinal) + 3;
        if (authorityStart < 3)
            return null;
        var authorityEnd = trimmed.IndexOfAny(['/', '?', '#'], authorityStart);
        var authority = authorityEnd < 0
            ? trimmed[authorityStart..]
            : trimmed[authorityStart..authorityEnd];
        if (trimmed.Contains('?') || trimmed.Contains('#') || authority.Contains('@')
            || uri.UserInfo.Length != 0 || !uri.IsDefaultPort
            || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            return null;

        var host = uri.Host.ToLowerInvariant();
        if (host != LinkedInHost && !host.EndsWith(LinkedInHostSuffix, StringComparison.Ordinal))
            return null;

        var path = uri.AbsolutePath;
        if (!path.StartsWith(PersonalProfilePathPrefix, StringComparison.Ordinal)
            || path.EndsWith("//", StringComparison.Ordinal) || path.Contains('\\'))
            return null;

        // Exactly one profile segment after /in/; one trailing slash is accepted and removed.
        var slug = path[PersonalProfilePathPrefix.Length..];
        if (slug.EndsWith('/'))
            slug = slug[..^1];
        if (slug.Length == 0 || slug.Contains('/')
            || slug.Contains("%2f", StringComparison.OrdinalIgnoreCase)
            || slug.Contains("%5c", StringComparison.OrdinalIgnoreCase))
            return null;

        // An encoded dot segment would normalize to "." or ".." and violate the single
        // profile-segment rule even though Uri.AbsolutePath still shows one segment.
        var decodedSlug = Uri.UnescapeDataString(slug);
        if (decodedSlug is "." or ".." || decodedSlug.Contains('/') || decodedSlug.Contains('\\'))
            return null;

        return $"https://{host}{PersonalProfilePathPrefix}{slug}";
    }
}
