namespace Urbanova.Application.AiEngine;

/// <summary>Stable internal failure categories for AI Engine probes (E1).</summary>
public enum AiEngineProbeFailureKind
{
    /// <summary>Transport-level failure: connection refused, DNS, TLS, peer closed, ...</summary>
    Network,

    /// <summary>The HTTP request timed out before a response was received.</summary>
    Timeout,

    /// <summary>The response was malformed: invalid JSON, unexpected shape or missing required fields.</summary>
    MalformedResponse,

    /// <summary>The service answered with 401 (missing or wrong key).</summary>
    Unauthorised,

    /// <summary>The service answered with 503 not_ready; see <see cref="AiEngineProbeException.RetryAfterSeconds"/>.</summary>
    NotReady,
}

/// <summary>
/// The exception probes throw for every defined failure: network, timeout, malformed response,
/// unauthorised and not-ready behavior. Caller cancellation is always rethrown as
/// <see cref="OperationCanceledException"/>, never wrapped here. Never carries the service key or
/// raw response bodies.
/// </summary>
public sealed class AiEngineProbeException : Exception
{
    public AiEngineProbeException(AiEngineProbeFailureKind kind, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
    }

    public AiEngineProbeException(AiEngineProbeFailureKind kind, string message, AiEngineErrorBody errorBody, int? retryAfterSeconds = null)
        : base(message)
    {
        Kind = kind;
        ErrorBody = errorBody;
        RetryAfterSeconds = retryAfterSeconds;
    }

    /// <summary>Stable category of the failure.</summary>
    public AiEngineProbeFailureKind Kind { get; }

    /// <summary>Parsed upstream ErrorBody, when the service sent one (401/503).</summary>
    public AiEngineErrorBody? ErrorBody { get; }

    /// <summary>Upstream Retry-After seconds when present (notably 30 for not_ready).</summary>
    public int? RetryAfterSeconds { get; }
}
