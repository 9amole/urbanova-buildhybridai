using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace Urbanova.IntegrationTests;

/// <summary>
/// One captured log record: the formatted message, every structured state value and the
/// exception text, so secrecy assertions can inspect all three (never just the message).
/// </summary>
public sealed record CapturedLog(
    string Category,
    LogLevel Level,
    string Message,
    IReadOnlyList<string> Values,
    string? Exception)
{
    public IEnumerable<string> AllText()
    {
        yield return Message;
        foreach (var value in Values)
            yield return value;
        if (Exception is not null)
            yield return Exception;
    }
}

/// <summary>
/// Test-only log capture used by the PR2 secrecy tests. Production configures Serilog as the
/// host's <see cref="ILoggerFactory"/>, so tests replace that factory (adding an
/// <see cref="ILoggerProvider"/> would be ignored by Serilog) and inspect real log output.
/// <para>
/// Capture is deliberately unfiltered — every level including Trace — so the secrecy
/// assertions do not depend on the host's configured minimum. That makes MVC's Trace-level
/// action-argument record part of the guarantee: the redacted request DTO must stay safe even
/// when the most verbose logging is enabled.
/// </para>
/// </summary>
public sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<CapturedLog> _entries = new();

    public IReadOnlyList<CapturedLog> Entries => _entries.ToArray();

    public ILogger CreateLogger(string categoryName) =>
        new CapturingLogger(categoryName, _entries);

    public void Dispose()
    {
    }

    /// <summary>
    /// Returns the first captured entry whose message, state values or exception contains
    /// <paramref name="secret"/> as a standalone token, or null. Alphanumeric boundaries keep a
    /// six-digit code from matching inside a longer value (trace ids, timestamps, hashes) while
    /// still catching it when it is logged as a distinct value.
    /// </summary>
    public CapturedLog? FindSecret(string secret)
    {
        var pattern = $"(?<![0-9A-Za-z]){Regex.Escape(secret)}(?![0-9A-Za-z])";
        return _entries.FirstOrDefault(entry =>
            entry.AllText().Any(text => Regex.IsMatch(text, pattern)));
    }

    /// <summary>Waits (bounded) for a log entry the background dispatcher writes asynchronously.</summary>
    public async Task<CapturedLog> WaitForEntryAsync(
        Func<CapturedLog, bool> predicate, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        while (true)
        {
            var match = _entries.FirstOrDefault(predicate);
            if (match is not null)
                return match;
            if (DateTime.UtcNow >= deadline)
                throw new TimeoutException("No matching log entry was captured in time.");
            await Task.Delay(25);
        }
    }

    private sealed class CapturingLogger(
        string category, ConcurrentQueue<CapturedLog> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;

            var values = state is IEnumerable<KeyValuePair<string, object?>> pairs
                ? pairs.Select(pair => pair.Value?.ToString() ?? string.Empty).ToArray()
                : [];

            entries.Enqueue(new CapturedLog(
                category,
                logLevel,
                formatter(state, exception),
                values,
                exception?.ToString()));
        }
    }
}

/// <summary>Routes every host logger to the capture above; registered in place of Serilog.</summary>
public sealed class CapturingLoggerFactory(CapturingLoggerProvider provider) : ILoggerFactory
{
    public ILogger CreateLogger(string categoryName) => provider.CreateLogger(categoryName);

    public void AddProvider(ILoggerProvider providerToAdd)
    {
        // All output already goes to the single capture behind CreateLogger.
    }

    public void Dispose()
    {
    }
}
