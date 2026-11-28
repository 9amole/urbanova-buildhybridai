using Microsoft.Extensions.Logging;
using Urbanova.Application.Email;

namespace Urbanova.Infrastructure.Email;

/// <summary>
/// Fallback when no provider is configured (Development only — non-Development fails fast at
/// startup). Logs that a message was NOT delivered (recipient masked, body/token never
/// logged); the account stays pending verification until delivery is configured. Nothing is
/// ever silently treated as verified.
/// </summary>
public sealed class NoneEmailSender(ILogger<NoneEmailSender> logger) : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        logger.LogWarning(
            "Email provider 'None': message NOT delivered (subject: {Subject}, recipient: {Recipient}). " +
            "Configure Email:Provider (Smtp or FileDrop) to deliver verification emails.",
            message.Subject, RecipientMask.Apply(message.To));
        return Task.CompletedTask;
    }
}
