namespace Urbanova.Application.AnalysisJobs;

/// <summary>
/// Stable error codes for the public asynchronous analysis-job endpoints (run/status/result).
/// Codes are part of the API contract: the Api layer maps them to HTTP status codes and surfaces
/// them as the ProblemDetails <c>code</c> extension; they must not change silently.
/// <para>
/// Only codes emitted by the read-only query surface and durable submission are defined here.
/// Write-side job codes (worker/scheduling/retry failures) belong to the future execution PR and
/// are deliberately absent.
/// </para>
/// </summary>
public static class AnalysisJobErrorCodes
{
    /// <summary>The requested project does not exist (run endpoint, project existence check).</summary>
    public const string ProjectNotFound = "PROJECT_NOT_FOUND";

    /// <summary>The project exists but is owned by another user (run endpoint).</summary>
    public const string ProjectForbidden = "PROJECT_FORBIDDEN";

    /// <summary>The requested analysis job does not exist (status/result).</summary>
    public const string JobNotFound = "ANALYSIS_JOB_NOT_FOUND";

    /// <summary>The analysis job exists but belongs to another user's project (status/result).</summary>
    public const string JobForbidden = "ANALYSIS_JOB_FORBIDDEN";

    /// <summary>The job is queued or running; no result can be served yet.</summary>
    public const string NotReady = "ANALYSIS_NOT_READY";

    /// <summary>The job failed; it has no result and stays failed by design.</summary>
    public const string JobFailed = "ANALYSIS_FAILED";

    /// <summary>The job is marked succeeded but no result row exists (inconsistent state).</summary>
    public const string ResultMissing = "ANALYSIS_RESULT_MISSING";

    /// <summary>The stored payload fails the persistence-boundary integrity checks (hash/size/UTF-8).</summary>
    public const string ResultIntegrityFailed = "ANALYSIS_RESULT_INTEGRITY_FAILED";

    /// <summary>The stored payload is not parseable as a schema 2.0 pipeline response.</summary>
    public const string ResultMalformed = "ANALYSIS_RESULT_MALFORMED";

    /// <summary>The stored payload declares a schema version this backend does not support.</summary>
    public const string ResultSchemaUnsupported = "ANALYSIS_RESULT_SCHEMA_UNSUPPORTED";

    /// <summary>The stored payload is well-formed but violates the approved response contract.</summary>
    public const string ResultInvalid = "ANALYSIS_RESULT_INVALID";

    /// <summary>Safe internal failure (including an unknown persisted job status value).</summary>
    public const string InternalError = "INTERNAL_ERROR";
}
