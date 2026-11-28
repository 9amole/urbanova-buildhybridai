using System.Threading.Channels;
using Urbanova.Application.Email;

namespace Urbanova.Infrastructure.Email;

/// <summary>Unbounded in-process queue — enqueue never blocks or awaits the request path.</summary>
public sealed class ChannelEmailQueue : IEmailQueue
{
    private readonly Channel<EmailMessage> _channel =
        Channel.CreateUnbounded<EmailMessage>(new UnboundedChannelOptions { SingleReader = true });

    public ChannelReader<EmailMessage> Reader => _channel.Reader;

    public void Enqueue(EmailMessage message) => _channel.Writer.TryWrite(message);

    public async Task EnqueueAsync(EmailMessage message, CancellationToken ct = default)
    {
        // The channel write is yield-free; we still honor the token for cancellation
        // contract completeness but will not block in practice.
        ct.ThrowIfCancellationRequested();
        _channel.Writer.TryWrite(message);
    }
}
