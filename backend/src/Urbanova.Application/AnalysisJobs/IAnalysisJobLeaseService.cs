namespace Urbanova.Application.AnalysisJobs;

/// <summary>
/// Atomic worker-side lease coordination for durable analysis jobs. Implementations must use the
/// database as the single authority: a claim changes the eligible rows and returns their new
/// attempt state in one statement, and renewal/release only succeed for the exact live
/// owner/attempt fence. No process-local lock may stand in for these operations.
/// </summary>
public interface IAnalysisJobLeaseService
{
    /// <summary>
    /// Claims up to <paramref name="batchSize"/> eligible jobs (queued, or running with an
    /// expired/null lease) in deterministic <c>CreatedAt</c>/<see cref="Guid"/> order. Each
    /// claimed job becomes running, is owned by <paramref name="workerId"/>, has its attempt count
    /// incremented and receives a lease of <paramref name="leaseDurationSeconds"/>.
    /// </summary>
    Task<IReadOnlyList<ClaimedAnalysisJob>> ClaimAsync(
        Guid workerId,
        int batchSize,
        int leaseDurationSeconds,
        CancellationToken cancellationToken);

    /// <summary>
    /// Extends the lease for the exact running owner/attempt when the lease is still live.
    /// Returns <c>false</c> (never throws) when the fence does not match or the lease is stale.
    /// </summary>
    Task<bool> RenewAsync(
        Guid jobId,
        Guid workerId,
        int attemptCount,
        int leaseDurationSeconds,
        CancellationToken cancellationToken);

    /// <summary>
    /// Releases the exact live running owner/attempt by returning the job to queued and clearing
    /// the lease owner and expiry. Attempt count, last-attempt timestamp and the active
    /// idempotency key are preserved, so the job stays inside the same idempotency slot and is
    /// claimable by the next attempt. Returns <c>false</c> (never throws) when the fence does not
    /// match or the lease is stale.
    /// </summary>
    Task<bool> ReleaseAsync(
        Guid jobId,
        Guid workerId,
        int attemptCount,
        CancellationToken cancellationToken);
}
