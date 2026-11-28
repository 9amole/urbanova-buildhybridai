using FluentAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Urbanova.Application.Email;
using Urbanova.Infrastructure.Email;

namespace Urbanova.UnitTests;

/// <summary>
/// Development file-drop transport: writes exactly one text file per message so testers can
/// read verification links without SMTP. Uses a temp folder — never the real AppData/mail.
/// </summary>
public sealed class FileDropEmailSenderTests
{
    [Fact]
    public async Task SendAsync_WritesOneFileWithRecipientSubjectAndBody()
    {
        var root = Path.Combine(Path.GetTempPath(), $"urbanova-maildrop-{Guid.NewGuid():N}");
        try
        {
            var sender = new FileDropEmailSender(
                Options.Create(new EmailOptions { DropPath = "mail" }),
                new FakeHostEnvironment { ContentRootPath = root });

            await sender.SendAsync(new EmailMessage("a@example.com", "Verify", "Body with token=abc"));

            var files = Directory.GetFiles(Path.Combine(root, "mail"));
            files.Should().ContainSingle();
            var content = await File.ReadAllTextAsync(files[0]);
            content.Should().Contain("To: a@example.com").And.Contain("Subject: Verify")
                .And.Contain("Body with token=abc");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private sealed class FakeHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "urbanova-tests";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
