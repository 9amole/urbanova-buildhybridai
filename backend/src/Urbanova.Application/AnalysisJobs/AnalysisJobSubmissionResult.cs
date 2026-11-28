namespace Urbanova.Application.AnalysisJobs;

/// <summary>
/// Result of a durable submission. The same <see cref="JobId"/> is returned for every replay of
/// an identical active request; <see cref="WasCreated"/> is diagnostic only and never exposed by
/// the public 202 response.
/// </summary>
public sealed class AnalysisJobSubmissionResult
{
    public Guid JobId { get; init; }

    /// <summary>Public lowercase lifecycle value (<c>queued</c> or <c>running</c> for a replay).</summary>
    public string Status { get; init; } = string.Empty;

    /// <summary><c>true</c> when this call inserted the job; <c>false</c> for an idempotent reuse.</summary>
    public bool WasCreated { get; init; }
}
