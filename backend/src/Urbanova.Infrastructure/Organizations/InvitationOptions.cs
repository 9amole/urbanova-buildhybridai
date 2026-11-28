using Microsoft.Extensions.Hosting;

namespace Urbanova.Infrastructure.Organizations;

/// <summary>
/// Binds to the "Invitations" configuration section. The URL template is a frontend link
/// containing exactly one <c>{token}</c> placeholder in the fragment, so the raw token is
/// never sent to the API in a query string. Production refuses a missing, malformed,
/// query-token or non-HTTPS template at startup; Development may use HTTP only for a
/// loopback host.
/// </summary>
public sealed class InvitationOptions
{
    public const string SectionName = "Invitations";
    public const string TokenPlaceholder = "{token}";

    /// <summary>Invitation lifetime in days (default/approved: 7).</summary>
    public int TokenLifetimeDays { get; set; } = 7;

    /// <summary>
    /// Link template embedded in invitation email. The hash router route keeps the token
    /// in the fragment (never the query string sent to a server).
    /// </summary>
    public string UrlTemplate { get; set; } = "http://localhost:5173/#/accept-invite?token={token}";

    /// <summary>Substitutes the raw token into the single validated placeholder.</summary>
    public string BuildAcceptUrl(string rawToken) =>
        UrlTemplate.Replace(TokenPlaceholder, Uri.EscapeDataString(rawToken), StringComparison.Ordinal);

    /// <summary>
    /// Startup validation. Runs for every environment so a malformed or unsafe template
    /// always fails fast; non-Development additionally requires an explicitly configured
    /// HTTPS URL.
    /// </summary>
    public void Validate(IHostEnvironment env, bool urlTemplateConfigured)
    {
        if (TokenLifetimeDays <= 0)
            throw new InvalidOperationException("Invitations:TokenLifetimeDays must be greater than zero.");

        if (!env.IsDevelopment() && !urlTemplateConfigured)
        {
            throw new InvalidOperationException(
                "Missing Invitations:UrlTemplate. Set Invitations__UrlTemplate to the absolute HTTPS " +
                "frontend invitation route containing one {token} fragment placeholder.");
        }

        if (string.IsNullOrWhiteSpace(UrlTemplate))
            throw new InvalidOperationException("Invitations:UrlTemplate is required.");
        if (UrlTemplate.Any(char.IsWhiteSpace))
            throw new InvalidOperationException("Invitations:UrlTemplate must not contain whitespace.");

        var placeholders = UrlTemplate.Split(TokenPlaceholder, StringSplitOptions.None).Length - 1;
        if (placeholders != 1)
            throw new InvalidOperationException(
                "Invitations:UrlTemplate must contain exactly one {token} placeholder.");

        if (!Uri.TryCreate(UrlTemplate, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException(
                "Invitations:UrlTemplate must be an absolute HTTP or HTTPS URL.");
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidOperationException("Invitations:UrlTemplate must not contain embedded credentials.");

        // Uri.Query/Fragment escape braces, so inspect the raw template separators to enforce
        // the token's location without accepting a percent-encoded query token.
        var fragmentStart = UrlTemplate.IndexOf('#', StringComparison.Ordinal);
        var queryStart = UrlTemplate.IndexOf('?', StringComparison.Ordinal);
        var query = queryStart >= 0 && (fragmentStart < 0 || queryStart < fragmentStart)
            ? UrlTemplate[queryStart..(fragmentStart < 0 ? UrlTemplate.Length : fragmentStart)]
            : string.Empty;
        var fragment = fragmentStart >= 0 ? UrlTemplate[(fragmentStart + 1)..] : string.Empty;

        if (query.Contains(TokenPlaceholder, StringComparison.Ordinal))
            throw new InvalidOperationException("Invitations:UrlTemplate must not place the token in the query string.");
        if (!fragment.Contains(TokenPlaceholder, StringComparison.Ordinal))
            throw new InvalidOperationException("Invitations:UrlTemplate must place the token in the URL fragment.");

        // Outside Development the token-bearing link must never travel over plain HTTP; only an
        // explicit loopback Development template may use HTTP (checked below).
        if (!env.IsDevelopment() && uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException(
                "Invitations:UrlTemplate must use HTTPS outside Development.");
        }

        if (env.IsDevelopment() && uri.Scheme == Uri.UriSchemeHttp && !uri.IsLoopback)
            throw new InvalidOperationException(
                "Invitations:UrlTemplate may use HTTP only for a loopback host in Development.");
    }
}
