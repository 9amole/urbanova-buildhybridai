using Urbanova.Application.Email;
using Urbanova.Infrastructure.Auth;

namespace Urbanova.Infrastructure.Email;

/// <summary>
/// Builds the outbound password-reset message. The raw token appears only in the configured
/// frontend fragment URL inside the body — it is never persisted, returned by the API or logged.
/// The MVP template is English-only; PR3 does not introduce localization.
/// </summary>
internal static class PasswordResetEmail
{
    public const string Subject = "Reset your Urbanova password";

    public static EmailMessage Compose(string to, string rawToken, PasswordResetOptions options)
    {
        var url = options.BuildResetUrl(rawToken);
        var body =
            $"""
            We received a request to reset the password for your Urbanova account.

            Choose a new password here:
            {url}

            This reset link can be used once and expires in {options.TokenLifetimeMinutes} minutes.
            If you did not request a password reset, you can safely ignore this message; your
            password will not change.
            """;

        return new EmailMessage(to, Subject, body);
    }
}
