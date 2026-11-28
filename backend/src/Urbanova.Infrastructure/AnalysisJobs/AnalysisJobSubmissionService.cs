using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Urbanova.Application.AnalysisJobs;
using Urbanova.Application.PipelineIntegration;
using Urbanova.Domain;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.Infrastructure.AnalysisJobs;

/// <summary>
/// EF Core implementation of durable analysis-job submission. The database, not a process-local
/// lock or dictionary, is the idempotency authority: <c>ActiveIdempotencyKey</c> is unique while
/// a job is queued/running, and a losing concurrent insert recovers by re-reading the winner and
/// returning it.
/// <para>
/// The write path has no pipeline call, file I/O, credential handling, scheduling, retry/lease
/// update or execution. It persists a queued job and returns; status/result reads remain in
/// <see cref="AnalysisJobQueryService"/>.
/// </para>
/// </summary>
public sealed class AnalysisJobSubmissionService(AppDbContext db) : IAnalysisJobSubmissionService
{
    /// <summary>
    /// Bounded retry count for the narrow terminal-transition race: a unique collision is
    /// re-read; if the winner has already become terminal (and released its slot), the insert is
    /// attempted again rather than reusing a terminal job.
    /// </summary>
    private const int MaxInsertAttempts = 4;

    /// <summary>
    /// Stable SQL Server index identifier for the active-idempotency slot. SQL Server exposes a
    /// unique violation as a number plus localized text, so the index name is the narrowest
    /// stable discriminator available: recovery is limited to this index, and every other unique
    /// violation (for example a primary-key collision) propagates unchanged.
    /// </summary>
    private const string ActiveIdempotencyIndexName = "IX_AnalysisJobs_ActiveIdempotencyKey";

    public async Task<AnalysisJobSubmissionResult> SubmitAsync(
        AnalysisJobSubmissionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var activeKey = AnalysisJob.ComputeActiveIdempotencyKey(
            request.RequestedByUserId,
            request.ProjectId,
            request.RequestHash);

        for (var attempt = 0; attempt < MaxInsertAttempts; attempt++)
        {
            var existing = await FindByActiveKeyAsync(activeKey, cancellationToken);

            if (existing is not null)
            {
                var reused = await ReuseOrRepairAsync(existing, activeKey, cancellationToken);

                if (reused is not null)
                {
                    return reused;
                }

                // The row was terminal despite still holding the slot (a defensive repair);
                // the slot is now free, so retry the insert instead of reusing a terminal job.
                continue;
            }

            var job = AnalysisJob.Create(
                request.ProjectId,
                request.RequestedByUserId,
                request.RequestJson,
                request.RequestHash,
                ToDomainMode(request.PipelineMode),
                request.ClipToBoundary);

            db.AnalysisJobs.Add(job);

            try
            {
                await db.SaveChangesAsync(cancellationToken);

                return new AnalysisJobSubmissionResult
                {
                    JobId = job.Id,
                    Status = AnalysisJobStatusMapper.Queued,
                    WasCreated = true,
                };
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
            {
                // Expected for a concurrent duplicate: discard the failed insert and re-read the
                // database winner on the next loop. Never surface this as a 500 collision.
                db.ChangeTracker.Clear();
            }
        }

        throw AnalysisJobException.InternalError(
            "The analysis job could not be submitted after repeated concurrent conflicts.");
    }

    private async Task<ActiveJobRow?> FindByActiveKeyAsync(
        string activeKey,
        CancellationToken cancellationToken)
        => await db.AnalysisJobs
            .AsNoTracking()
            .Where(job => job.ActiveIdempotencyKey == activeKey)
            .Select(job => new ActiveJobRow(job.Id, job.Status))
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Returns the queued/running winner or releases a stale terminal slot. A terminal job is
    /// never reused, even if an inconsistent row somehow still carries the key.
    /// </summary>
    private async Task<AnalysisJobSubmissionResult?> ReuseOrRepairAsync(
        ActiveJobRow existing,
        string activeKey,
        CancellationToken cancellationToken)
    {
        if (existing.Status is AnalysisStatus.Queued or AnalysisStatus.Running)
        {
            return new AnalysisJobSubmissionResult
            {
                JobId = existing.JobId,
                Status = AnalysisJobStatusMapper.ToStatusValue(existing.Status),
                WasCreated = false,
            };
        }

        // Defensive invariant repair: terminal transitions clear the key atomically, so this
        // branch only handles legacy/corrupt rows. The conditional update cannot overwrite a
        // newer active slot held by another job, and the status predicate ensures a row that
        // became active between the read and this update is never stripped of its live slot.
        await db.AnalysisJobs
            .Where(job => job.Id == existing.JobId
                && job.ActiveIdempotencyKey == activeKey
                && (job.Status == AnalysisStatus.Succeeded || job.Status == AnalysisStatus.Failed))
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(job => job.ActiveIdempotencyKey, (string?)null)
                    .SetProperty(job => job.UpdatedAt, DateTimeOffset.UtcNow),
                cancellationToken);

        return null;
    }

    private static AnalysisPipelineMode ToDomainMode(AiPipelineMode mode) => mode switch
    {
        AiPipelineMode.Proxy => AnalysisPipelineMode.Proxy,
        AiPipelineMode.Satellite => AnalysisPipelineMode.Satellite,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), "Pipeline mode must be a defined value."),
    };

    /// <summary>
    /// True only for the database-enforced active-idempotency collision — SQL Server 2601/2627
    /// naming <see cref="ActiveIdempotencyIndexName"/>, including wrapped exceptions. Every other
    /// unique violation is a defect and must surface rather than masquerade as an idempotent
    /// replay.
    /// </summary>
    private static bool IsUniqueConstraintViolation(DbUpdateException exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException { Number: 2601 or 2627 } sql
                && sql.Message.Contains(ActiveIdempotencyIndexName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Minimal read projection used for winner discovery/replay.</summary>
    private sealed record ActiveJobRow(Guid JobId, AnalysisStatus Status);
}
