using Microsoft.Extensions.Hosting;

namespace Urbanova.Infrastructure.Auth;

/// <summary>
/// Binds to the "PasswordReset" configuration section. The URL template is a frontend link
/// containing exactly one <c>{token}</c> placeholder in the fragment. Production refuses a
/// missing, malformed, query-token or non-HTTPS template at startup; Development may use
/// HTTP only for a loopback host.
/// </summary>
public sealed class PasswordResetOptions
{
    public const string SectionName = "PasswordReset";
    public const string TokenPlaceholder = "{token}";

    /// <summary>Opaque reset-token lifetime in minutes (default/approved: 30).</summary>
    public int TokenLifetimeMinutes { get; set; } = 30;

    /// <summary>Minimum seconds between issuances for one account (default/approved: 60).</summary>
    public int CooldownSeconds { get; set; } = 60;

    /// <summary>Maximum issuances in the rolling previous hour for one account (default/approved: 5).</summary>
    public int MaxIssuancesPerHour { get; set; } = 5;

    /// <summary>
    /// Link template embedded in the reset email. The approved Development default puts the
    /// raw token in the fragment (never the query string), so it does not reach server logs.
    /// </summary>
    public string UrlTemplate { get; set; } = "http://localhost:5173/reset-password#token={token}";

    /// <summary>Substitutes the raw token into the single validated placeholder.</summary>
    public string BuildResetUrl(string rawToken) =>
        UrlTemplate.Replace(TokenPlaceholder, rawToken, StringComparison.Ordinal);

    /// <summary>
    /// Startup validation. Runs for every environment so a malformed unsafe template always
    /// fails fast; non-Development additionally requires an explicitly configured HTTPS URL.
    /// </summary>
    public void Validate(IHostEnvironment env, bool urlTemplateConfigured)
    {
        if (TokenLifetimeMinutes <= 0)
            throw new InvalidOperationException("PasswordReset:TokenLifetimeMinutes must be greater than zero.");
        if (CooldownSeconds < 0)
            throw new InvalidOperationException("PasswordReset:CooldownSeconds cannot be negative.");
        if (MaxIssuancesPerHour <= 0)
            throw new InvalidOperationException("PasswordReset:MaxIssuancesPerHour must be greater than zero.");

        if (!env.IsDevelopment() && !urlTemplateConfigured)
        {
            throw new InvalidOperationException(
                "Missing PasswordReset:UrlTemplate. Set PasswordReset__UrlTemplate to the absolute HTTPS " +
                "frontend reset route containing one {token} fragment placeholder.");
        }

        if (string.IsNullOrWhiteSpace(UrlTemplate))
            throw new InvalidOperationException("PasswordReset:UrlTemplate is required.");
        if (UrlTemplate.Any(char.IsWhiteSpace))
            throw new InvalidOperationException("PasswordReset:UrlTemplate must not contain whitespace.");

        var placeholders = UrlTemplate.Split(TokenPlaceholder, StringSplitOptions.None).Length - 1;
        if (placeholders != 1)
        {
            throw new InvalidOperationException(
                "PasswordReset:UrlTemplate must contain exactly one {token} placeholder.");
        }

        if (!Uri.TryCreate(UrlTemplate, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException(
                "PasswordReset:UrlTemplate must be an absolute HTTP or HTTPS URL.");
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidOperationException("PasswordReset:UrlTemplate must not contain embedded credentials.");

        // Uri.Query/Fragment escape braces, so inspect the raw template separators to enforce
        // the token's location without accepting a percent-encoded query token.
        var fragmentStart = UrlTemplate.IndexOf('#', StringComparison.Ordinal);
        var queryStart = UrlTemplate.IndexOf('?', StringComparison.Ordinal);
        var query = queryStart >= 0 && (fragmentStart < 0 || queryStart < fragmentStart)
            ? UrlTemplate[queryStart..(fragmentStart < 0 ? UrlTemplate.Length : fragmentStart)]
            : string.Empty;
        var fragment = fragmentStart >= 0 ? UrlTemplate[(fragmentStart + 1)..] : string.Empty;

        if (query.Contains(TokenPlaceholder, StringComparison.Ordinal))
            throw new InvalidOperationException("PasswordReset:UrlTemplate must not place the token in the query string.");
        if (!fragment.Contains(TokenPlaceholder, StringComparison.Ordinal))
            throw new InvalidOperationException("PasswordReset:UrlTemplate must place the token in the URL fragment.");

        // Outside Development the token-bearing link must never travel over plain HTTP; only an
        // explicit loopback Development template may use HTTP (checked below).
        if (!env.IsDevelopment() && uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException(
                "PasswordReset:UrlTemplate must use HTTPS outside Development.");
        }

        if (env.IsDevelopment() && uri.Scheme == Uri.UriSchemeHttp && !uri.IsLoopback)
        {
            throw new InvalidOperationException(
                "PasswordReset:UrlTemplate may use HTTP only for a loopback host in Development.");
        }
    }
}
