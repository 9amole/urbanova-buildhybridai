using Urbanova.Application.AiEngine.Contract2;

namespace Urbanova.Application.AiEngine;

/// <summary>
/// Every defined E3 analyse-client failure. Caller cancellation is always rethrown unwrapped as
/// <see cref="OperationCanceledException"/>, never wrapped here. <b>Never carries the service key, the raw
/// request/response body, or an untrusted request id as correlation.</b> HTTP status, upstream code, message,
/// details, upstream request_id, retryable and Retry-After are preserved when upstream supplies them.
/// </summary>
internal sealed class AiEngineAnalyseException : Exception
{
    public AiEngineAnalyseException(AiEngineAnalyseFailureKind kind, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
    }

    public AiEngineAnalyseException(
        AiEngineAnalyseFailureKind kind,
        string message,
        int? httpStatus,
        AiContractErrorBody? errorBody,
        string? retryAfterRaw = null,
        long? retryAfterSeconds = null,
        bool mockOnly = false,
        bool liveNotImplemented = false)
        : base(message)
    {
        Kind = kind;
        HttpStatus = httpStatus;
        ErrorBody = errorBody;
        RetryAfterRaw = retryAfterRaw;
        RetryAfterSeconds = retryAfterSeconds;
        MockOnly = mockOnly;
        LiveNotImplemented = liveNotImplemented;
    }

    /// <summary>Stable category of the failure.</summary>
    public AiEngineAnalyseFailureKind Kind { get; }

    /// <summary>HTTP status when an upstream response was received; null for transport/timeout/before-transport failures.</summary>
    public int? HttpStatus { get; }

    /// <summary>Parsed strict upstream ErrorBody, when present; upstream <c>request_id</c> preserved; never raw content.</summary>
    public AiContractErrorBody? ErrorBody { get; }

    /// <summary>Raw <c>Retry-After</c> header value when present (malformed values preserved verbatim, not applied).</summary>
    public string? RetryAfterRaw { get; }

    /// <summary>Parsed <c>Retry-After</c> delta-seconds when well-formed (non-negative integer); null otherwise. No retry is performed.</summary>
    public long? RetryAfterSeconds { get; }

    /// <summary>True for <c>busy</c> (503) / <c>deadline</c> (504): official-mock-only at pinned baseline; not a live guarantee.</summary>
    public bool MockOnly { get; }

    /// <summary>True for <c>not_implemented</c> (501): live-route-not-implemented at pinned baseline.</summary>
    public bool LiveNotImplemented { get; }
}
