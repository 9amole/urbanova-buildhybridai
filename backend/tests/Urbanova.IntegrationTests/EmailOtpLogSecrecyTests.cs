using System.Net;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Urbanova.Application.Auth;
using Urbanova.Application.Email;

namespace Urbanova.IntegrationTests;

/// <summary>
/// PR2 LOW-2: raw OTP secrecy under logging. The host's real log pipeline is captured at every
/// level including Trace (where MVC logs action arguments) — formatted messages, structured
/// state values and exception text — while a wrong code, a successful code and a resent code
/// travel through the production paths. None of them may appear in any log output.
/// </summary>
public sealed class EmailOtpLogSecrecyTests : EmailOtpTestBase
{
    private readonly CapturingLoggerProvider _logs = new();

    protected override Action<IServiceCollection>? ConfigureTestServices => services =>
    {
        // Serilog is the host's ILoggerFactory, so replace the factory itself (the log capture
        // then sees every category, including EF Core and the email dispatcher).
        services.RemoveAll<ILoggerFactory>();
        services.AddSingleton<ILoggerFactory>(new CapturingLoggerFactory(_logs));
    };

    [Fact]
    public async Task WrongSuccessfulAndResentOtps_NeverReachLogOutput()
    {
        AssertCaptureIsWired();

        var email = UniqueEmail("log-otp");
        var (_, otp) = await RegisterAndCaptureAsync(email);

        // The object MVC formats at Trace must already be safe on its own.
        var probe = new VerifyEmailOtpRequest(email, otp);
        probe.ToString().Should().NotContain(otp);
        probe.ToString().Should().NotContain(email);

        // A wrong code that is not the all-zero placeholder, so the assertion cannot match an
        // unrelated zero run in framework log output.
        var wrongCode = ((int.Parse(otp) + 1) % 1_000_000).ToString("D6");
        wrongCode.Should().NotBe(otp);

        using (var wrong = await VerifyOtpAsync(email, wrongCode))
            wrong.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var identity = await IdentityAsync(email);
        await AgeLatestChallengeAsync(identity.Id, TimeSpan.FromSeconds(61));

        using (var resend = await ResendAsync(email))
            resend.StatusCode.Should().Be(HttpStatusCode.Accepted);

        var messages = await Email.WaitForMessageCountAsync(m => m.To == email, 2);
        var resentOtp = TestEmailSink.ExtractOtp(messages[^1]);

        using (var success = await VerifyOtpAsync(email, resentOtp))
            success.StatusCode.Should().Be(HttpStatusCode.OK);

        AssertNotLogged(otp, "registration OTP");
        AssertNotLogged(wrongCode, "submitted wrong OTP");
        AssertNotLogged(resentOtp, "resent OTP");

        // Positive control: the Trace record that used to carry the request DTO was captured,
        // so the assertions above are not vacuous.
        _logs.Entries.Should().Contain(
            entry => entry.Category == "Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker"
                && entry.Level == LogLevel.Trace
                && entry.Message.Contains("VerifyEmailOtp", StringComparison.Ordinal),
            "MVC's Trace action-argument record must be captured for the redaction to be proven");
    }

    private void AssertNotLogged(string code, string label)
    {
        var match = _logs.FindSecret(code);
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
            "the capturing logger must be wired at Trace level, otherwise the MVC action-argument record would escape the secrecy assertions");
    }
}

/// <summary>
/// PR2 LOW-2, delivery-failure branch: when the configured sender throws, the dispatcher logs
/// the failure without the message body. The OTP that was in the undelivered email must not
/// appear in that log entry (or anywhere else).
/// </summary>
public sealed class EmailOtpDispatchFailureLogSecrecyTests : EmailOtpTestBase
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
    public async Task OtpInsideAFailedDispatch_NeverReachesTheFailureLog()
    {
        var email = UniqueEmail("log-dispatch-failure");
        (await RegisterAsync(email)).StatusCode.Should().Be(HttpStatusCode.Accepted);

        var message = await _sender.WaitForMessageAsync(m => m.To == email);
        var otp = TestEmailSink.ExtractOtp(message);

        var failure = await _logs.WaitForEntryAsync(entry =>
            entry.Message.Contains("Email delivery failed", StringComparison.Ordinal));

        var masked = $"{email[0]}***{email[email.IndexOf('@')..]}";
        failure.Values.Should().Contain(masked,
            "the failure entry records the masked recipient, proving the entry was captured");
        failure.AllText().Any(text => text.Contains(email, StringComparison.Ordinal))
            .Should().BeFalse("the recipient must stay masked in logs");
        failure.AllText().Any(text => text.Contains(otp, StringComparison.Ordinal))
            .Should().BeFalse("the failed email body (and its OTP) must never be logged");

        var match = _logs.FindSecret(otp);
        match.Should().BeNull(
            $"the failed-dispatch OTP must never appear in log output, but was found in {match?.Category}: {match?.Message}");
    }
}

/// <summary>
/// Records each attempted delivery, then fails it — exercises the dispatcher's failure branch
/// while still letting the test read the code that was in the undelivered message.
/// </summary>
internal sealed class RecordingFailingEmailSender : IEmailSender
{
    private readonly object _gate = new();
    private readonly List<EmailMessage> _messages = [];

    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _messages.Add(message);
        }

        throw new InvalidOperationException("Simulated SMTP transport failure.");
    }

    public async Task<EmailMessage> WaitForMessageAsync(
        Func<EmailMessage, bool> predicate, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        while (true)
        {
            lock (_gate)
            {
                var match = _messages.FirstOrDefault(predicate);
                if (match is not null)
                    return match;
            }

            if (DateTime.UtcNow >= deadline)
                throw new TimeoutException("No matching email send was attempted in time.");
            await Task.Delay(25);
        }
    }
}
