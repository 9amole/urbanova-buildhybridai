using System.Text.RegularExpressions;
using Urbanova.Application.Email;
using Xunit.Sdk;

namespace Urbanova.IntegrationTests;

/// <summary>
/// In-memory <see cref="IEmailSender"/> registered by <see cref="TestApp"/> for every test
/// host: no test ever contacts SMTP or writes drop files. Tests read captured messages —
/// including the verification token inside the body — straight from memory.
/// </summary>
public sealed class TestEmailSink : IEmailSender
{
    private readonly object _gate = new();
    private readonly List<EmailMessage> _messages = [];

    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _messages.Add(message);
        }
        return Task.CompletedTask;
    }

    public IReadOnlyList<EmailMessage> Snapshot()
    {
        lock (_gate)
        {
            return _messages.ToArray();
        }
    }

    /// <summary>
    /// Drops every captured message. Used by the shared collection fixture between tests so a
    /// later test can never observe a previous test's delivery.
    /// </summary>
    public void Clear()
    {
        lock (_gate)
        {
            _messages.Clear();
        }
    }

    /// <summary>Waits (bounded) for the background dispatcher to deliver a matching message.</summary>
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
                throw new TimeoutException("No matching email was dispatched in time.");
            await Task.Delay(25);
        }
    }

    /// <summary>Extracts the single-use token from a verification email body/link.</summary>
    public static string ExtractVerificationToken(EmailMessage message)
    {
        var match = Regex.Match(message.Body, @"token=([A-Za-z0-9_\-]+)");
        if (!match.Success)
            throw new InvalidOperationException("The email body contains no verification token.");
        return match.Groups[1].Value;
    }

    /// <summary>Extracts the opaque token from a password-reset email fragment link.</summary>
    public static string ExtractPasswordResetToken(EmailMessage message)
    {
        var match = Regex.Match(message.Body, @"#token=([A-Za-z0-9_\-]+)");
        if (!match.Success)
            throw new InvalidOperationException("The email body contains no password-reset fragment token.");
        return match.Groups[1].Value;
    }

    /// <summary>Extracts the 6-digit OTP from a registration or resend verification email.</summary>
    public static string ExtractOtp(EmailMessage message)
    {
        var match = Regex.Match(message.Body, @"code is:\s*([0-9]{6})");
        if (!match.Success)
            throw new InvalidOperationException("The email body contains no 6-digit verification code.");
        return match.Groups[1].Value;
    }

    /// <summary>Waits (bounded) until at least <paramref name="count"/> matching messages exist.</summary>
    public async Task<IReadOnlyList<EmailMessage>> WaitForMessageCountAsync(
        Func<EmailMessage, bool> predicate, int count, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        while (true)
        {
            lock (_gate)
            {
                var matches = _messages.Where(predicate).ToArray();
                if (matches.Length >= count)
                    return matches;
            }
            if (DateTime.UtcNow >= deadline)
                throw new TimeoutException($"Fewer than {count} matching emails were dispatched in time.");
            await Task.Delay(25);
        }
    }

    /// <summary>
    /// Bounded quiet-period assertion for negative email expectations. Waits until the
    /// matching count reaches <paramref name="expectedCount"/>, then requires that count to
    /// remain stable for <paramref name="quietPeriod"/>. A late unexpected matching message
    /// fails immediately; a count that never stabilizes fails at <paramref name="timeout"/>.
    /// Unlike a single fixed sleep, this both observes the quiet interval and detects a
    /// message arriving during it.
    /// </summary>
    public async Task AssertNoMessageArrivesAsync(
        Func<EmailMessage, bool> predicate,
        int expectedCount,
        TimeSpan? quietPeriod = null,
        TimeSpan? timeout = null)
    {
        var quiet = quietPeriod ?? TimeSpan.FromMilliseconds(300);
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        var stableSince = DateTime.UtcNow;

        while (true)
        {
            int count;
            lock (_gate)
            {
                count = _messages.Count(predicate);
            }

            if (count > expectedCount)
            {
                throw new XunitException(
                    $"An unexpected matching email arrived: expected {expectedCount}, observed {count}.");
            }

            if (count < expectedCount)
            {
                stableSince = DateTime.UtcNow;
            }
            else if (DateTime.UtcNow - stableSince >= quiet)
            {
                return;
            }

            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException(
                    $"The matching email count did not stabilize at {expectedCount} within the timeout.");
            }

            await Task.Delay(25);
        }
    }
}
