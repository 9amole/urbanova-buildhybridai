using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using Urbanova.Application.Email;

namespace Urbanova.Infrastructure.Email;

/// <summary>
/// MailKit SMTP transport. Configured entirely from the "Email" section; credentials come
/// from user-secrets/environment variables only. No default host — the provider fails fast
/// at startup when Smtp.Host is missing (see <see cref="EmailDependencyInjection"/>).
/// </summary>
public sealed class SmtpEmailSender(IOptions<EmailOptions> options) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        var email = options.Value;

        var mime = new MimeMessage
        {
            Subject = message.Subject,
            Body = new TextPart("plain") { Text = message.Body },
        };
        mime.From.Add(new MailboxAddress(email.FromName, email.FromAddress));
        mime.To.Add(MailboxAddress.Parse(message.To));

        using var client = new SmtpClient();
        await client.ConnectAsync(
            email.Smtp.Host,
            email.Smtp.Port,
            email.Smtp.UseStartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.Auto,
            ct);
        if (!string.IsNullOrWhiteSpace(email.Smtp.Username))
            await client.AuthenticateAsync(email.Smtp.Username, email.Smtp.Password, ct);
        await client.SendAsync(mime, ct);
        await client.DisconnectAsync(quit: true, ct);
    }
}
