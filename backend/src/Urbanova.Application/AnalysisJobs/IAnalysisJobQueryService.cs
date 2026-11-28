namespace Urbanova.Application.AnalysisJobs;

/// <summary>
/// Read-only query surface behind the public analysis-job endpoints. Deliberately narrow:
/// <list type="bullet">
/// <item>project existence/ownership for the run endpoint,</item>
/// <item>job status projection,</item>
/// <item>fully verified result payloads.</item>
/// </list>
/// There is no creation, scheduling, update, cancellation or deletion method; writes belong to
/// <see cref="IAnalysisJobSubmissionService"/> and the future execution increment, and the
/// status/result endpoints are pure reads. Implementations live in Infrastructure (EF Core);
/// callers stay persistence-free.
/// </summary>
public interface IAnalysisJobQueryService
{
    /// <summary>
    /// Verifies that the project exists and belongs to <paramref name="ownerId"/>, in that order
    /// (existence → ownership). Throws <see cref="AnalysisJobException"/> with
    /// <see cref="AnalysisJobErrorCodes.ProjectNotFound"/> or
    /// <see cref="AnalysisJobErrorCodes.ProjectForbidden"/>; returns normally when owned.
    /// </summary>
    Task EnsureProjectOwnedAsync(Guid ownerId, Guid projectId, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the job status projection. Throws <see cref="AnalysisJobException"/> with
    /// <see cref="AnalysisJobErrorCodes.JobNotFound"/> (missing) or
    /// <see cref="AnalysisJobErrorCodes.JobForbidden"/> (another user's project). No payload is
    /// loaded.
    /// </summary>
    Task<AnalysisJobStatusResponse> GetStatusAsync(Guid ownerId, Guid jobId, CancellationToken cancellationToken);

    /// <summary>
    /// Resolves the job's validated result payload. Gate order: not found → forbidden →
    /// not-ready/failed → missing result → integrity → strict parse → schema version → contract
    /// validation. Only a fully verified payload is returned; every failure is a coded
    /// <see cref="AnalysisJobException"/>.
    /// </summary>
    Task<ValidatedAnalysisResultContent> GetResultAsync(Guid ownerId, Guid jobId, CancellationToken cancellationToken);
}
