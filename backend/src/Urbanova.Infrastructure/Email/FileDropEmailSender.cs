using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Urbanova.Application.Email;

namespace Urbanova.Infrastructure.Email;

/// <summary>
/// Development-only transport: writes each message to a text file under
/// <see cref="EmailOptions.DropPath"/> (git-ignored) so testers can read verification links
/// without an SMTP server. <see cref="EmailDependencyInjection"/> refuses this provider
/// outside Development. Tokens land on disk only in the local drop folder — never in logs.
/// </summary>
public sealed class FileDropEmailSender(IOptions<EmailOptions> options, IHostEnvironment env) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        var dropPath = options.Value.DropPath;
        var directory = Path.IsPathRooted(dropPath)
            ? dropPath
            : Path.Combine(env.ContentRootPath, dropPath);
        Directory.CreateDirectory(directory);

        var file = Path.Combine(
            directory,
            $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(
            file,
            $"To: {message.To}{Environment.NewLine}" +
            $"Subject: {message.Subject}{Environment.NewLine}{Environment.NewLine}" +
            message.Body,
            ct);
    }
}
