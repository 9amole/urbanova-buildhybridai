using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Urbanova.Application.AnalysisJobs;

namespace Urbanova.Infrastructure.AnalysisJobs;

/// <summary>
/// Disabled-by-default background worker foundation. When enabled it claims at most
/// <see cref="AnalysisWorkerOptions.BatchSize"/> eligible jobs and renews their leases; it never
/// invokes a pipeline, writes a result or moves a job to a terminal state. Exceptions are logged
/// and retried after the poll interval, so a database outage cannot crash the host or turn the
/// loop into a tight spin. On graceful shutdown the held leases are released with an independent
/// five-second budget so a cancelled host token cannot skip the release attempt.
/// </summary>
public sealed class AnalysisJobWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<AnalysisWorkerOptions> options,
    ILogger<AnalysisJobWorker> logger) : BackgroundService
{
    private const string FoundationWarning =
        "Analysis worker foundation enabled: no real analysis executor exists; " +
        "claimed jobs remain Running while leased; this mode is not for production execution.";

    private static readonly TimeSpan ShutdownReleaseTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Random per-process lease owner. Deliberately never logged: logs carry counts and failure
    /// context, not the owner token or request payloads.
    /// </summary>
    private readonly Guid _workerId = Guid.NewGuid();

    /// <summary>Attempt fences for the jobs this process currently owns.</summary>
    private readonly Dictionary<Guid, int> _active = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;

        if (!settings.Enabled)
        {
            // Disabled means no database scope and no timer: the submission-only behavior is
            // exactly the same as before this worker existed.
            return;
        }

        // One-time, identifier-free operator warning: this mode coordinates leases only, so
        // every claimed job reports running while nothing executes it.
        logger.LogWarning(FoundationWarning);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await RunCycleAsync(settings, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    // Never include request payloads, lease owners or credentials in worker logs.
                    logger.LogError(ex,
                        "Analysis worker cycle failed; retrying after the poll interval.");
                }

                try
                {
                    await Task.Delay(
                        TimeSpan.FromSeconds(Math.Max(1, settings.PollIntervalSeconds)),
                        stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }
        finally
        {
            await ReleaseActiveLeasesAsync();
        }
    }

    private async Task RunCycleAsync(
        AnalysisWorkerOptions settings,
        CancellationToken cancellationToken)
    {
        var batchSize = Math.Max(1, settings.BatchSize);
        var leaseDurationSeconds = Math.Max(
            AnalysisWorkerOptionsValidator.MinimumLeaseDurationSeconds,
            settings.LeaseDurationSeconds);

        await using var scope = scopeFactory.CreateAsyncScope();
        var leases = scope.ServiceProvider.GetRequiredService<IAnalysisJobLeaseService>();

        // Renew every lease that was already held when this cycle started, before any claim SQL
        // can block. Otherwise a slow claim can outlive the remaining lease and hand the job to
        // another worker mid-cycle.
        var lost = new List<Guid>();

        foreach (var (jobId, attemptCount) in _active.ToArray())
        {
            try
            {
                if (!await leases.RenewAsync(
                        jobId,
                        _workerId,
                        attemptCount,
                        leaseDurationSeconds,
                        cancellationToken))
                {
                    lost.Add(jobId);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Keep the fence and retry on the next cycle; losing a single renewal is not
                // enough reason to abandon every other active lease.
                logger.LogError(ex,
                    "Analysis worker failed to renew an active lease; retrying on the next cycle.");
            }
        }

        if (lost.Count > 0)
        {
            foreach (var jobId in lost)
            {
                _active.Remove(jobId);
            }

            logger.LogWarning(
                "Analysis worker lost {Count} active lease(s) and will not renew them again.",
                lost.Count);
        }

        // Capacity is computed after failed renewals are removed, and newly claimed jobs are not
        // renewed again until the next cycle.
        var capacity = batchSize - _active.Count;
        if (capacity <= 0)
        {
            return;
        }

        var claimed = await leases.ClaimAsync(
            _workerId,
            capacity,
            leaseDurationSeconds,
            cancellationToken);

        if (claimed.Count > 0)
        {
            foreach (var job in claimed)
            {
                _active[job.JobId] = job.AttemptCount;
            }

            logger.LogInformation(
                "Analysis worker claimed {Count} job(s).", claimed.Count);
        }
    }

    private async Task ReleaseActiveLeasesAsync()
    {
        if (_active.Count == 0)
        {
            return;
        }

        // Independent budget: the host's stopping token is already cancelled here, so passing it
        // to the release calls would guarantee that no lease is ever cleared on shutdown.
        using var releaseCts = new CancellationTokenSource(ShutdownReleaseTimeout);

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var leases = scope.ServiceProvider.GetRequiredService<IAnalysisJobLeaseService>();

            foreach (var (jobId, attemptCount) in _active.ToArray())
            {
                try
                {
                    await leases.ReleaseAsync(jobId, _workerId, attemptCount, releaseCts.Token);
                }
                catch (OperationCanceledException)
                {
                    logger.LogWarning(
                        "Analysis worker lease release exceeded the shutdown budget; remaining leases will expire.");
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex,
                        "Analysis worker failed to release an active lease; it will expire instead.");
                }
            }
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning(
                "Analysis worker could not open a scope to release leases within the shutdown budget.");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex,
                "Analysis worker could not release its active leases; they will expire instead.");
        }
        finally
        {
            _active.Clear();
        }
    }
}
