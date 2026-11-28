namespace Urbanova.Application.AnalysisJobs;

/// <summary>
/// Minimal result of one successful claim: the job id, the newly assigned attempt number (the
/// fence for later renewal/release) and the database-assigned lease expiry.
/// </summary>
public sealed record ClaimedAnalysisJob(Guid JobId, int AttemptCount, DateTimeOffset LeaseExpiresAt);
