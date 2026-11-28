namespace Urbanova.Application.AnalysisJobs;

/// <summary>
/// Coded failure for the public analysis-job query surface. The Api layer maps
/// <see cref="ErrorCode"/> to an HTTP status code and returns the code in the ProblemDetails
/// payload. Messages are safe to return: they never contain payload content, hashes, tokens or
/// stack traces.
/// </summary>
public sealed class AnalysisJobException : Exception
{
    public AnalysisJobException(string errorCode, string message)
        : base(message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ErrorCode = errorCode;
    }

    /// <summary>Stable code from <see cref="AnalysisJobErrorCodes"/>.</summary>
    public string ErrorCode { get; }

    /// <summary>404: the project does not exist. Existence is checked before ownership.</summary>
    public static AnalysisJobException ProjectNotFound() =>
        new(AnalysisJobErrorCodes.ProjectNotFound, "The project was not found.");

    /// <summary>403: the project exists but is not owned by the caller.</summary>
    public static AnalysisJobException ProjectForbidden() =>
        new(AnalysisJobErrorCodes.ProjectForbidden, "You do not have access to this project.");

    /// <summary>404: the analysis job does not exist.</summary>
    public static AnalysisJobException JobNotFound() =>
        new(AnalysisJobErrorCodes.JobNotFound, "The analysis job was not found.");

    /// <summary>403: the job's project is not owned by the caller.</summary>
    public static AnalysisJobException JobForbidden() =>
        new(AnalysisJobErrorCodes.JobForbidden, "You do not have access to this analysis job.");

    /// <summary>409: queued/running jobs have no servable result yet.</summary>
    public static AnalysisJobException NotReady() =>
        new(AnalysisJobErrorCodes.NotReady, "The analysis job has not produced a result yet.");

    /// <summary>409: failed jobs are terminal; they never expose a result.</summary>
    public static AnalysisJobException JobFailed() =>
        new(AnalysisJobErrorCodes.JobFailed, "The analysis job failed and has no result.");

    /// <summary>500: succeeded job without a result row (persistence inconsistency).</summary>
    public static AnalysisJobException ResultMissing() =>
        new(AnalysisJobErrorCodes.ResultMissing, "The analysis job is marked succeeded but no result was stored.");

    /// <summary>500: stored payload fails integrity checks (hash, size or encoding).</summary>
    public static AnalysisJobException ResultIntegrityFailed() =>
        new(
            AnalysisJobErrorCodes.ResultIntegrityFailed,
            "The stored analysis result failed its integrity checks; the payload is never served unverified.");

    /// <summary>500: stored payload is not parseable as a schema 2.0 pipeline response.</summary>
    public static AnalysisJobException ResultMalformed() =>
        new(AnalysisJobErrorCodes.ResultMalformed, "The stored analysis result is not a valid pipeline response payload.");

    /// <summary>500: stored payload declares an unsupported schema version.</summary>
    public static AnalysisJobException ResultSchemaUnsupported() =>
        new(
            AnalysisJobErrorCodes.ResultSchemaUnsupported,
            "The stored analysis result uses a schema version this backend does not support.");

    /// <summary>500: stored payload violates the approved response contract.</summary>
    public static AnalysisJobException ResultInvalid() =>
        new(
            AnalysisJobErrorCodes.ResultInvalid,
            "The stored analysis result does not satisfy the approved pipeline response contract.");

    /// <summary>500: safe internal failure (no internal detail is exposed).</summary>
    public static AnalysisJobException InternalError(string message) =>
        new(AnalysisJobErrorCodes.InternalError, message);
}
