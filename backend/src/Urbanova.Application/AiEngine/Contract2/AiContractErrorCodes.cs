namespace Urbanova.Application.AiEngine.Contract2;

/// <summary>
/// Upstream <c>ErrorInfo.code</c> literal set at AI SHA 8d42852 (closed). NOT every code is reachable in live mode:
/// <c>job_running</c> (409), <c>rate_limited</c> (429), <c>cancelled</c> (499), <c>busy</c>/<c>deadline</c> in live
/// mode are NOT implemented upstream; <c>busy</c> (503) and <c>deadline</c> (504) occur in the official mock only.
/// See <see cref="AiEngineAnalyseFailureKind"/>. Unknown codes are rejected; no production mapping claims live support.
/// </summary>
internal static class AiContractErrorCodes
{
    public const string BadJson = "bad_json";                 // 400
    public const string Unauthorised = "unauthorised";         // 401
    public const string NotFound = "not_found";                // 404
    public const string JobRunning = "job_running";            // 409 upstream-listed; NOT implemented live at baseline; NOT mapped
    public const string TooLarge = "too_large";                // 413
    public const string UnsupportedFile = "unsupported_file";  // 415
    public const string InvalidRequest = "invalid_request";    // 422
    public const string RateLimited = "rate_limited";          // 429 upstream-listed; NOT implemented live at baseline; NOT mapped
    public const string Cancelled = "cancelled";               // 499 upstream-listed; caller cancellation is unwrapped by E3; NOT mapped
    public const string Internal = "internal";                 // 500
    public const string NotImplemented = "not_implemented";    // 501 live-route-not-implemented at baseline
    public const string Busy = "busy";                         // 503 official-mock-only at baseline
    public const string NotReady = "not_ready";                // 503
    public const string Deadline = "deadline";                 // 504 official-mock-only at baseline

    private static readonly HashSet<string> Known =
    [
        BadJson, Unauthorised, NotFound, JobRunning, TooLarge, UnsupportedFile, InvalidRequest, RateLimited,
        Cancelled, Internal, NotImplemented, Busy, NotReady, Deadline,
    ];

    public static bool IsKnown(string? code) => code is not null && Known.Contains(code);
}
