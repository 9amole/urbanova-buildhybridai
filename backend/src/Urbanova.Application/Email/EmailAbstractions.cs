namespace Urbanova.Application.Email;

/// <summary>One outbound plain-text email. Never persisted; the body may carry a secret
/// (e.g. a verification token), so it must never be logged.</summary>
public sealed record EmailMessage(string To, string Subject, string Body);

/// <summary>
/// Transport abstraction for outbound email (SMTP in non-Development, file drop in
/// Development, in-memory capture in tests). Implementations must not log message bodies.
/// </summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken ct = default);
}

/// <summary>
/// In-process hand-off so request paths (registration) never wait on SMTP or file I/O —
/// preserving the VULN-003 timing posture. Enqueue is non-blocking; a background dispatcher
/// delivers each message at most once.
/// </summary>
public interface IEmailQueue
{
    void Enqueue(EmailMessage message);
    Task EnqueueAsync(EmailMessage message, CancellationToken ct = default);
}
