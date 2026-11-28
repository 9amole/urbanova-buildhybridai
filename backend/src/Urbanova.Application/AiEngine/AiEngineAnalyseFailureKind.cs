namespace Urbanova.Application.AiEngine;

/// <summary>
/// Stable internal failure categories for the private E3 analyse client. Caller cancellation is always rethrown
/// unwrapped as <see cref="OperationCanceledException"/> and is never wrapped here. No category asserts a live
/// upstream feature that is not implemented at pinned AI SHA 8d42852. No automatic retry is performed.
/// </summary>
internal enum AiEngineAnalyseFailureKind
{
    /// <summary>Transport-level failure: connection refused, DNS, TLS, peer closed, ...</summary>
    Network,

    /// <summary>The configured E3 client safety timeout elapsed; distinct from caller cancellation. NOT an upstream SLA.</summary>
    Timeout,

    /// <summary>Malformed/incomplete response, unsupported contract version, size overflow, or strict-parse failure.</summary>
    MalformedResponse,

    /// <summary>Request could not be built/sent: invalid envelope, size overflow, invalid correlation. Fails before transport.</summary>
    InvalidRequest,

    /// <summary>Correlation mismatch: response request_id (or echoed X-Request-Id) does not match the submitted request. Fails closed.</summary>
    CorrelationMismatch,

    /// <summary>HTTP 400 <c>bad_json</c>.</summary>
    BadJson,

    /// <summary>HTTP 401 <c>unauthorised</c>.</summary>
    Unauthorised,

    /// <summary>HTTP 404 <c>not_found</c>.</summary>
    NotFound,

    /// <summary>HTTP 413 <c>too_large</c>.</summary>
    TooLarge,

    /// <summary>HTTP 415 <c>unsupported_file</c>.</summary>
    UnsupportedFile,

    /// <summary>HTTP 422 <c>invalid_request</c>.</summary>
    InvalidRequestUpstream,

    /// <summary>HTTP 500 <c>internal</c>.</summary>
    Internal,

    /// <summary>HTTP 501 <c>not_implemented</c>; live-route-not-implemented at pinned baseline.</summary>
    NotImplemented,

    /// <summary>HTTP 503 <c>not_ready</c>.</summary>
    NotReady,

    /// <summary>HTTP 503 <c>busy</c>; official-mock-only at pinned baseline (live 503 busy NOT implemented upstream).</summary>
    BusyMockOnly,

    /// <summary>HTTP 504 <c>deadline</c>; official-mock-only at pinned baseline (live 504 deadline NOT implemented upstream).</summary>
    DeadlineMockOnly,

    /// <summary>
    /// Any other non-success status / upstream code (e.g. 409 job_running, 429 rate_limited, 499 cancelled): the
    /// upstream ErrorBody is still parsed and preserved; NO live-support mapping is claimed. Not retried.
    /// </summary>
    UpstreamError,
}
