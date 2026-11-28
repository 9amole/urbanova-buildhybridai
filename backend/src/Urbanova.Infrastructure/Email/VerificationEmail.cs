using Urbanova.Application.Email;
using Urbanova.Infrastructure.Auth;

namespace Urbanova.Infrastructure.Email;

/// <summary>
/// Builds the outbound verification messages. The raw OTP and the raw link token appear only
/// in the body — they are never persisted, never logged, and never returned by any API
/// response. The MVP template is English-only: PR2 does not introduce localization.
/// </summary>
internal static class VerificationEmail
{
    /// <summary>
    /// First verification email: 6-digit OTP (10-minute default) plus the existing single-use
    /// link as a temporary fallback (24-hour default).
    /// </summary>
    public static EmailMessage Compose(
        string to, string rawLinkToken, string rawOtp, EmailVerificationOptions options)
    {
        var url = options.UrlTemplate.Replace(
            "{token}", Uri.EscapeDataString(rawLinkToken), StringComparison.Ordinal);

        var body =
            $"""
            Welcome to Urbanova.

            Your verification code is: {rawOtp}
            It expires in {options.OtpLifetimeMinutes} minutes.

            Prefer a link? Confirm your email address to activate your account and sign in:

            {url}

            The link can be used once and expires in {options.TokenLifetimeHours} hours.
            If you did not create this account, you can safely ignore this message.
            """;

        return new EmailMessage(to, "Verify your Urbanova email", body);
    }

    /// <summary>
    /// Resend email: a fresh OTP only. The raw link token from the first email is not
    /// recoverable (only its hash is stored), so the original link is not repeated here.
    /// </summary>
    public static EmailMessage ComposeResend(string to, string rawOtp, EmailVerificationOptions options)
    {
        var body =
            $"""
            Welcome to Urbanova.

            Your new verification code is: {rawOtp}
            It expires in {options.OtpLifetimeMinutes} minutes.

            If you still have the earlier verification email, its link keeps working until it expires.
            If you did not request this code, you can safely ignore this message.
            """;

        return new EmailMessage(to, "Your new Urbanova verification code", body);
    }
}
