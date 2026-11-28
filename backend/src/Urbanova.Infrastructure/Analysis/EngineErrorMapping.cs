using Urbanova.Application.AiEngine;
using Urbanova.Application.AiEngine.Contract2;
using Urbanova.Application.EngineWorkspaces;

namespace Urbanova.Infrastructure.Analysis;

/// <summary>
/// PR-3 error rules in one place: what an engine failure becomes for the frontend (codes of
/// docs/ENGINE_WORKSPACE_API.md) and whether it may be retried. Works for both the E3 analyse client
/// (<see cref="AiEngineAnalyseException"/>) and the quick-route client (<see cref="EngineCallException"/>).
/// </summary>
internal static class EngineErrorMapping
{
    /// <summary>A normalised view of an engine failure.</summary>
    internal readonly record struct Failure(
        int? HttpStatus, string? EngineCode, long? RetryAfterSeconds, bool IsTimeout, bool IsNetwork,
        IReadOnlyList<AiContractErrorDetail> Details, string Message);

    public static Failure? Describe(Exception exception) => exception switch
    {
        EngineCallException e => new Failure(e.HttpStatus, e.EngineCode, e.RetryAfterSeconds, e.IsTimeout, e.IsNetwork, e.Details, e.Message),
        AiEngineAnalyseException a => new Failure(
            a.HttpStatus, a.ErrorBody?.Error.Code, a.RetryAfterSeconds,
            a.Kind == AiEngineAnalyseFailureKind.Timeout, a.Kind == AiEngineAnalyseFailureKind.Network,
            a.ErrorBody?.Error.Details ?? [], a.Message),
        _ => null,
    };

    /// <summary>Retry only 502/503/504 and network timeouts. Never a 4xx (409 and 429 included), never a refused connection.</summary>
    public static bool IsRetryable(Exception exception)
    {
        if (Describe(exception) is not { } f)
        {
            return false;
        }

        if (f.HttpStatus is { } status)
        {
            return status is 502 or 503 or 504;
        }

        return f.IsTimeout;
    }

    public static long? RetryAfter(Exception exception) => Describe(exception)?.RetryAfterSeconds;

    public static EngineWorkspaceException ToWorkspaceError(Exception exception)
    {
        if (exception is EngineWorkspaceException already)
        {
            return already;
        }

        if (Describe(exception) is not { } f)
        {
            return new EngineWorkspaceException(EngineErrorCodes.EngineUnavailable, 502, "The AI Engine answer could not be used.", inner: exception);
        }

        var details = f.Details.Select(d => new EngineErrorDetail(d.Loc, d.Msg)).ToList();

        if (f.HttpStatus is null)
        {
            return f.IsTimeout
                ? new EngineWorkspaceException(EngineErrorCodes.EngineDeadline, 504, "The AI Engine did not answer in time.", inner: exception)
                : exception is AiEngineAnalyseException { Kind: not AiEngineAnalyseFailureKind.Network } analyse
                    ? Malformed(analyse)
                    : new EngineWorkspaceException(EngineErrorCodes.EngineUnavailable, 503, f.Message, inner: exception);
        }

        return f.HttpStatus.Value switch
        {
            409 => new EngineWorkspaceException(EngineErrorCodes.JobRunning, 409,
                "An analysis for this job is already running on the engine.", f.RetryAfterSeconds, details, f.EngineCode, exception),
            429 => new EngineWorkspaceException(EngineErrorCodes.EngineBusy, 503,
                "The AI Engine is rate limiting requests; try again shortly.", f.RetryAfterSeconds ?? 30, details, f.EngineCode, exception),
            503 when f.EngineCode == AiContractErrorCodes.Busy => new EngineWorkspaceException(EngineErrorCodes.EngineBusy, 503,
                "The AI Engine is running its maximum number of analyses; try again shortly.", f.RetryAfterSeconds ?? 30, details, f.EngineCode, exception),
            502 or 503 => new EngineWorkspaceException(EngineErrorCodes.EngineUnavailable, 503,
                "The AI Engine is unavailable or not ready.", f.RetryAfterSeconds, details, f.EngineCode, exception),
            504 => new EngineWorkspaceException(EngineErrorCodes.EngineDeadline, 504,
                "The AI Engine deadline passed before the work finished.", null, details, f.EngineCode, exception),
            400 or 413 or 415 or 422 => new EngineWorkspaceException(EngineErrorCodes.EngineRejected, 422,
                f.Message, null, details, f.EngineCode, exception),
            // 401 means this backend's service key is wrong: an operator problem, not the user's request.
            _ => new EngineWorkspaceException(EngineErrorCodes.EngineUnavailable, 502,
                $"The AI Engine returned HTTP {f.HttpStatus.Value}.", null, [], f.EngineCode, exception),
        };
    }

    private static EngineWorkspaceException Malformed(AiEngineAnalyseException exception) =>
        exception.Kind is AiEngineAnalyseFailureKind.InvalidRequest
            ? new EngineWorkspaceException(EngineErrorCodes.EngineRejected, 422, exception.Message, inner: exception)
            : new EngineWorkspaceException(EngineErrorCodes.EngineUnavailable, 502, "The AI Engine answer could not be used: " + exception.Message, inner: exception);
}

/// <summary>
/// At most <see cref="MaxRetries"/> retries, only when <see cref="EngineErrorMapping.IsRetryable"/>. The wait honours
/// <c>Retry-After</c>; when the engine asks for longer than <see cref="MaxRetryAfter"/>, the failure is returned
/// at once (as <c>engine_busy</c> with that Retry-After) instead of holding the caller's request.
/// </summary>
internal sealed class EngineRetryPolicy
{
    public const int MaxRetries = 2;
    public static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan[] Backoff = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)];

    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    public EngineRetryPolicy(Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _delay = delay ?? Task.Delay;
    }

    /// <summary>Runs <paramref name="call"/> (given the 0-based attempt number); returns the result or throws the mapped error.</summary>
    public async Task<T> ExecuteAsync<T>(Func<int, CancellationToken, Task<T>> call, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await call(attempt, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception) when (exception is EngineCallException or AiEngineAnalyseException)
            {
                if (attempt >= MaxRetries || !EngineErrorMapping.IsRetryable(exception))
                {
                    throw EngineErrorMapping.ToWorkspaceError(exception);
                }

                var wait = EngineErrorMapping.RetryAfter(exception) is { } seconds
                    ? TimeSpan.FromSeconds(seconds)
                    : Backoff[Math.Min(attempt, Backoff.Length - 1)];
                if (wait > MaxRetryAfter)
                {
                    throw EngineErrorMapping.ToWorkspaceError(exception);
                }

                await _delay(wait, ct).ConfigureAwait(false);
            }
        }
    }
}
