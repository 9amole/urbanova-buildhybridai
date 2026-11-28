using System.Net;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Urbanova.Application.Auth;
using Urbanova.Application.Email;

namespace Urbanova.IntegrationTests;

/// <summary>
/// PR3 secrecy under the real host log pipeline, captured at every level including MVC Trace:
/// reset tokens, emails and both password fields must never appear in formatted messages,
/// structured values or exception text while forgot + validation + successful reset run.
/// </summary>
public sealed class PasswordResetLogSecrecyTests : PasswordResetTestBase
{
    private readonly CapturingLoggerProvider _logs = new();

    protected override Action<IServiceCollection>? ConfigureTestServices => services =>
    {
        services.RemoveAll<ILoggerFactory>();
        services.AddSingleton<ILoggerFactory>(new CapturingLoggerFactory(_logs));
    };

    [Fact]
    public async Task ResetTokenEmailAndPasswords_NeverReachLogOutput()
    {
        AssertCaptureIsWired();

        var email = UniqueEmail("log-reset");
        await RegisterLegacyAndReadAsync(email);
        var token = await ForgotAndCaptureTokenAsync(email);

        new ForgotPasswordRequest(email).ToString().Should().NotContain(email);
        new ResetPasswordRequest(token, NewPassword, NewPassword).ToString()
            .Should().NotContain(token).And.NotContain(NewPassword);

        using (var weak = await ResetAsync(token, "password123"))
            weak.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using (var success = await ResetAsync(token))
            success.StatusCode.Should().Be(HttpStatusCode.OK);

        AssertNotLogged(token, "password-reset token");
        AssertNotLogged(NewPassword, "new password");
        AssertNotLogged("password123", "rejected password");

        var resetActionEntries = _logs.Entries
            .Where(entry => entry.Message.Contains("ResetPassword", StringComparison.Ordinal)
                            || entry.Message.Contains("ForgotPassword", StringComparison.Ordinal))
            .ToArray();
        resetActionEntries.Should().Contain(
            entry => entry.Category == "Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker"
                     && entry.Level == LogLevel.Trace
                     && entry.Message.Contains("ResetPassword", StringComparison.Ordinal),
            "MVC's Trace action-argument record must be captured for the redaction to be proven");
        resetActionEntries.Should().Contain(
            entry => entry.Category == "Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker"
                     && entry.Level == LogLevel.Trace
                     && entry.Message.Contains("ForgotPassword", StringComparison.Ordinal),
            "the forgot-password action argument must also be captured");
        resetActionEntries.SelectMany(entry => entry.AllText())
            .Any(text => text.Contains(email, StringComparison.Ordinal))
            .Should().BeFalse("the account email is redacted from both recovery request Trace records");
    }

    private void AssertNotLogged(string secret, string label)
    {
        var match = _logs.FindSecret(secret);
        match.Should().BeNull(
            $"{label} must never appear in log output, but was found in {match?.Category}: {match?.Message}");
    }

    private void AssertCaptureIsWired()
    {
        var marker = "capture-" + Guid.NewGuid().ToString("N");
        Factory.Services.GetRequiredService<ILoggerFactory>()
            .CreateLogger("log-capture-control")
            .LogTrace("trace log capture control {Marker}", marker);

        _logs.FindSecret(marker).Should().NotBeNull(
            "the capturing logger must be wired at Trace level");
    }
}

/// <summary>
/// PR3 delivery-failure branch: a failed reset-email send logs only the constant subject and
/// masked recipient — never the body, token, password or full address.
/// </summary>
public sealed class PasswordResetDispatchFailureLogSecrecyTests : PasswordResetTestBase
{
    private readonly CapturingLoggerProvider _logs = new();
    private readonly RecordingFailingEmailSender _sender = new();

    protected override Action<IServiceCollection>? ConfigureTestServices => services =>
    {
        services.RemoveAll<ILoggerFactory>();
        services.AddSingleton<ILoggerFactory>(new CapturingLoggerFactory(_logs));

        services.RemoveAll<IEmailSender>();
        services.AddSingleton<IEmailSender>(_sender);
    };

    [Fact]
    public async Task ResetTokenInsideAFailedDispatch_NeverReachesTheFailureLog()
    {
        var email = UniqueEmail("log-reset-dispatch");
        await RegisterLegacyAndReadAsync(email);

        using (var response = await ForgotAsync(email))
            await AssertNeutralForgotAsync(response);

        var message = await _sender.WaitForMessageAsync(m => m.To == email && IsResetMail(m));
        message.Subject.Should().Be(ResetMailSubject);
        var token = TestEmailSink.ExtractPasswordResetToken(message);

        var failure = await _logs.WaitForEntryAsync(entry =>
            entry.Message.Contains("Email delivery failed", StringComparison.Ordinal));

        var masked = $"{email[0]}***{email[email.IndexOf('@')..]}";
        failure.Values.Should().Contain(masked,
            "the failure entry records the masked recipient, proving it was captured");
        failure.Values.Should().Contain(ResetMailSubject);
        failure.AllText().Any(text => text.Contains(email, StringComparison.Ordinal))
            .Should().BeFalse("the recipient must stay masked");
        failure.AllText().Any(text => text.Contains(token, StringComparison.Ordinal))
            .Should().BeFalse("the failed email body (and its token) must never be logged");

        _logs.FindSecret(token).Should().BeNull();
    }
}
