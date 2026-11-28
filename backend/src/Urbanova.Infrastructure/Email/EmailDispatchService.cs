using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Urbanova.Application.Email;

namespace Urbanova.Infrastructure.Email;

/// <summary>
/// Single background consumer that delivers queued messages through <see cref="IEmailSender"/>,
/// so SMTP/file-drop latency never reaches an API response (registration timing parity —
/// VULN-003). Delivery is at-most-once: a failed send is logged WITHOUT the message body or
/// token (recipient masked) and the message is dropped; callers can request a fresh OTP via
/// the resend endpoint, but there is no outbox/retry (documented limitation).
/// </summary>
public sealed class EmailDispatchService(
    ChannelEmailQueue queue,
    IEmailSender sender,
    ILogger<EmailDispatchService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var message in queue.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await sender.SendAsync(message, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // Never log the body (it may carry a verification token); mask the recipient.
                    logger.LogError(ex,
                        "Email delivery failed; message dropped. Subject: {Subject}, recipient: {Recipient}",
                        message.Subject, RecipientMask.Apply(message.To));
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host shutdown — normal.
        }
    }
}
