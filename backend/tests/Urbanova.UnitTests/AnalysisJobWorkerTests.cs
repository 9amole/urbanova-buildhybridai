using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Urbanova.Application.AnalysisJobs;
using Urbanova.Infrastructure.AnalysisJobs;

namespace Urbanova.UnitTests;

/// <summary>
/// Analysis worker foundation behavior that does not need a database: the disabled path creates
/// no scope, existing leases are renewed before any claim, failed renewals free capacity for the
/// same cycle, cycles never overlap, the enabled path warns once, failures back off instead of
/// spinning/crashing, cancellation stays quiet and graceful shutdown releases with an independent
/// (non-host-token) budget. Real claim/renew/release SQL is covered against LocalDB in the
/// integration suite.
/// </summary>
public sealed class AnalysisJobWorkerTests
{
    [Fact]
    public async Task Worker_Disabled_DoesNotCreateAScope()
    {
        var scopeFactory = new CountingScopeFactory();
        var worker = new AnalysisJobWorker(
            scopeFactory,
            Options.Create(new AnalysisWorkerOptions { Enabled = false }),
            NullLogger<AnalysisJobWorker>.Instance);

        await worker.StartAsync(CancellationToken.None);
        await Task.Delay(250);
        await worker.StopAsync(CancellationToken.None);

        scopeFactory.Calls.Should().Be(0,
            "the disabled path must not open a database scope or start a timer");
    }

    [Fact]
    public async Task Worker_Enabled_LogsTheFoundationWarningExactlyOnce_WithoutIdentifiers()
    {
        var logger = new CollectingLogger<AnalysisJobWorker>();
        var leaseService = new SequencingLeaseService();
        var worker = new AnalysisJobWorker(
            BuildProvider(leaseService).GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new AnalysisWorkerOptions
            {
                Enabled = true,
                PollIntervalSeconds = 1,
                LeaseDurationSeconds = 3,
                BatchSize = 1,
            }),
            logger);

        await worker.StartAsync(CancellationToken.None);

        // BackgroundService schedules ExecuteAsync on .NET 10, so wait until the first cycle is
        // observably running; the warning is emitted before any claim can be recorded.
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (leaseService.Calls.All(call => call.Operation != "claim")
               && DateTime.UtcNow < deadline)
        {
            await Task.Delay(25);
        }

        await worker.StopAsync(CancellationToken.None);

        var warnings = logger.Entries
            .Where(entry => entry.Level == LogLevel.Warning)
            .ToArray();

        warnings.Should().ContainSingle("the foundation warning is emitted once per process");
        var warning = warnings[0];
        warning.Message.Should().Contain("no real analysis executor exists");
        warning.Message.Should().Contain("remain Running while leased");
        warning.Message.Should().Contain("not for production execution");
        warning.Message.Should().NotMatchRegex(
            "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}",
            "the warning must not contain a worker, lease or job identifier");
    }

    [Fact]
    public async Task Worker_Disabled_DoesNotLogTheFoundationWarning()
    {
        var logger = new CollectingLogger<AnalysisJobWorker>();
        var worker = new AnalysisJobWorker(
            new CountingScopeFactory(),
            Options.Create(new AnalysisWorkerOptions { Enabled = false }),
            logger);

        await worker.StartAsync(CancellationToken.None);
        await Task.Delay(250);
        await worker.StopAsync(CancellationToken.None);

        logger.Entries.Should().NotContain(entry =>
            entry.Message.Contains("foundation", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Worker_RenewsHeldLeasesBeforeClaiming_AndDoesNotRenewNewClaimsInTheSameCycle()
    {
        var leaseService = new SequencingLeaseService();
        var worker = BuildWorker(leaseService, new AnalysisWorkerOptions
        {
            Enabled = true,
            PollIntervalSeconds = 1,
            LeaseDurationSeconds = 3,
            BatchSize = 3,
        });

        await worker.StartAsync(CancellationToken.None);
        await leaseService.ThirdClaim.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await worker.StopAsync(CancellationToken.None);

        // Assert against the calls recorded up to the third claim. A later poll cycle may
        // legitimately renew the held leases again before shutdown completes; that is correct
        // worker behavior and not what this test pins.
        var calls = leaseService.CallsAtThirdClaim;
        var renewA = calls
            .Select((call, index) => (call, index))
            .Where(item => item.call.Operation == "renew" && item.call.JobId == leaseService.JobA)
            .ToArray();
        var secondClaim = calls
            .Select((call, index) => (call, index))
            .Single(item => item.call.Operation == "claim" && item.call.Cycle == 2);
        var thirdClaim = calls
            .Select((call, index) => (call, index))
            .Single(item => item.call.Operation == "claim" && item.call.Cycle == 3);
        var renewB = calls
            .Select((call, index) => (call, index))
            .Where(item => item.call.Operation == "renew" && item.call.JobId == leaseService.JobB)
            .ToArray();

        renewA.Should().NotBeEmpty("the previously claimed lease is renewed in cycle 2");
        renewA[0].index.Should().BeLessThan(secondClaim.index,
            "every held lease is renewed before any claim SQL runs");
        secondClaim.call.BatchSize.Should().Be(2,
            "capacity is computed after renewals, so one of three slots remains free");
        renewB.Should().NotBeEmpty("the cycle-2 claim is renewed from cycle 3 onward");
        renewB.Should().OnlyContain(item => item.call.Cycle == 3,
            "a job claimed in cycle 2 is not renewed again in that same cycle");
        renewB[0].index.Should().BeGreaterThan(secondClaim.index)
            .And.BeLessThan(thirdClaim.index);
    }

    [Fact]
    public async Task Worker_FailedRenewalFreesCapacityForAClaimInTheSameCycle()
    {
        var leaseService = new SequencingLeaseService();
        leaseService.FailedRenewals.Add(leaseService.JobA);
        var worker = BuildWorker(leaseService, new AnalysisWorkerOptions
        {
            Enabled = true,
            PollIntervalSeconds = 1,
            LeaseDurationSeconds = 3,
            BatchSize = 1,
        });

        await worker.StartAsync(CancellationToken.None);
        await leaseService.SecondClaim.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await worker.StopAsync(CancellationToken.None);

        var calls = leaseService.Calls;
        var renewA = calls
            .Select((call, index) => (call, index))
            .Single(item => item.call.Operation == "renew" && item.call.JobId == leaseService.JobA);
        var secondClaim = calls
            .Select((call, index) => (call, index))
            .Single(item => item.call.Operation == "claim" && item.call.Cycle == 2);

        renewA.index.Should().BeLessThan(secondClaim.index);
        secondClaim.call.BatchSize.Should().Be(1,
            "the lost lease frees its slot for a claim in the same cycle");
        calls.Where(call => call.Operation == "release").Select(call => call.JobId)
            .Should().NotContain(leaseService.JobA,
                "a lease whose renewal failed is no longer owned and is never released");
    }

    [Fact]
    public async Task Worker_PollCyclesDoNotOverlapWhenClaimIsBlocked()
    {
        var leaseService = new GatedLeaseService();
        var worker = BuildWorker(leaseService, new AnalysisWorkerOptions
        {
            Enabled = true,
            PollIntervalSeconds = 1,
            LeaseDurationSeconds = 3,
            BatchSize = 1,
        });

        await worker.StartAsync(CancellationToken.None);
        await leaseService.FirstClaimEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await Task.Delay(300);
        leaseService.ClaimCalls.Should().Be(1,
            "a second cycle must not start while the first claim is still in flight");

        leaseService.Gate.TrySetResult();
        await leaseService.SecondClaimEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await worker.StopAsync(CancellationToken.None);

        leaseService.ClaimCalls.Should().BeGreaterThanOrEqualTo(2);
    }

    [Fact]
    public async Task Worker_Cancellation_StopsCleanlyWithoutErrorLogs()
    {
        var leaseService = new CancellationBlockingLeaseService();
        var logger = new CollectingLogger<AnalysisJobWorker>();
        var worker = new AnalysisJobWorker(
            BuildProvider(leaseService).GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new AnalysisWorkerOptions
            {
                Enabled = true,
                PollIntervalSeconds = 1,
                LeaseDurationSeconds = 3,
                BatchSize = 1,
            }),
            logger);

        await worker.StartAsync(CancellationToken.None);
        await leaseService.ClaimEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await worker.StopAsync(CancellationToken.None);

        logger.Entries.Should().NotContain(entry => entry.Level >= LogLevel.Error,
            "normal host cancellation is not an error");
    }

    [Fact]
    public async Task Worker_ReleaseFailureDuringShutdown_DoesNotPropagateAndLogsAWarning()
    {
        var leaseService = new ReleaseThrowingLeaseService();
        var logger = new CollectingLogger<AnalysisJobWorker>();
        var worker = new AnalysisJobWorker(
            BuildProvider(leaseService).GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new AnalysisWorkerOptions
            {
                Enabled = true,
                PollIntervalSeconds = 1,
                LeaseDurationSeconds = 3,
                BatchSize = 1,
            }),
            logger);

        await worker.StartAsync(CancellationToken.None);
        await leaseService.Claimed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var stop = async () => await worker.StopAsync(CancellationToken.None);
        await stop.Should().NotThrowAsync("a failed release must not crash shutdown");
        leaseService.ReleaseCalls.Should().Be(1);
        logger.Entries.Should().Contain(entry =>
                entry.Level == LogLevel.Warning
                && entry.Message.Contains("failed to release", StringComparison.OrdinalIgnoreCase),
            "an abandoned lease is reported safely and left to expire");
    }

    [Fact]
    public async Task Worker_Enabled_BacksOffAfterAFailureInsteadOfSpinning()
    {
        var leaseService = new ThrowingLeaseService();
        await using var provider = BuildProvider(leaseService);

        var worker = new AnalysisJobWorker(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new AnalysisWorkerOptions
            {
                Enabled = true,
                PollIntervalSeconds = 1,
                LeaseDurationSeconds = 3,
                BatchSize = 1,
            }),
            NullLogger<AnalysisJobWorker>.Instance);

        await worker.StartAsync(CancellationToken.None);

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (leaseService.ClaimCalls < 2 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(25);
        }

        await worker.StopAsync(CancellationToken.None);

        leaseService.ClaimCalls.Should().BeGreaterThanOrEqualTo(2,
            "a failed cycle is retried, not allowed to crash the host");
        leaseService.Intervals.Should().HaveCountGreaterThanOrEqualTo(1);
        leaseService.Intervals.Should().OnlyContain(interval =>
                interval >= TimeSpan.FromMilliseconds(800),
            "the retry waits for the poll interval instead of becoming a tight loop");
        leaseService.ReleaseCalls.Should().Be(0, "a failed claim never owned a lease");
    }

    [Fact]
    public async Task Worker_GracefulShutdown_ReleasesWithAnIndependentCancellationBudget()
    {
        var leaseService = new RecordingLeaseService();
        await using var provider = BuildProvider(leaseService);

        var worker = new AnalysisJobWorker(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new AnalysisWorkerOptions
            {
                Enabled = true,
                PollIntervalSeconds = 1,
                LeaseDurationSeconds = 3,
                BatchSize = 1,
            }),
            NullLogger<AnalysisJobWorker>.Instance);

        await worker.StartAsync(CancellationToken.None);
        await leaseService.Claimed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await worker.StopAsync(CancellationToken.None);

        leaseService.ReleaseCalls.Should().Be(1, "the owned lease is released on graceful stop");
        leaseService.ReleaseToken.Should().NotBeNull();
        leaseService.ReleaseToken!.Value.CanBeCanceled.Should().BeTrue(
            "release uses its own bounded token");
        leaseService.ReleaseToken.Value.IsCancellationRequested.Should().BeFalse(
            "the host stopping token is not reused for release");
        leaseService.ClaimedJobId.Should().Be(leaseService.ReleasedJobId);
        leaseService.ClaimedAttemptCount.Should().Be(leaseService.ReleasedAttemptCount);
    }

    [Fact]
    public void Worker_Instances_UseDistinctRandomWorkerIds()
    {
        static Guid ReadWorkerId(AnalysisJobWorker worker) =>
            (Guid)typeof(AnalysisJobWorker)
                .GetField("_workerId", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(worker)!;

        var first = NewDisabledWorker();
        var second = NewDisabledWorker();

        ReadWorkerId(first).Should().NotBe(Guid.Empty);
        ReadWorkerId(second).Should().NotBe(Guid.Empty);
        ReadWorkerId(first).Should().NotBe(ReadWorkerId(second),
            "each process instance gets its own random lease owner");
    }

    private static AnalysisJobWorker NewDisabledWorker() => new(
        new CountingScopeFactory(),
        Options.Create(new AnalysisWorkerOptions { Enabled = false }),
        NullLogger<AnalysisJobWorker>.Instance);

    private static AnalysisJobWorker BuildWorker(
        IAnalysisJobLeaseService leaseService,
        AnalysisWorkerOptions options) => new(
        BuildProvider(leaseService).GetRequiredService<IServiceScopeFactory>(),
        Options.Create(options),
        NullLogger<AnalysisJobWorker>.Instance);

    private static ServiceProvider BuildProvider(IAnalysisJobLeaseService leaseService)
    {
        var services = new ServiceCollection();
        services.AddSingleton(leaseService);
        return services.BuildServiceProvider();
    }

    private sealed record LeaseCall(int Cycle, string Operation, Guid JobId, int BatchSize = 0);

    private sealed record CapturedEntry(
        LogLevel Level,
        string Message,
        IReadOnlyList<string> Values,
        string? Exception);

    private sealed class CollectingLogger<T> : ILogger<T>
    {
        private readonly ConcurrentQueue<CapturedEntry> _entries = new();

        public IReadOnlyList<CapturedEntry> Entries => _entries.ToArray();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var values = state is IEnumerable<KeyValuePair<string, object?>> pairs
                ? pairs.Select(pair => pair.Value?.ToString() ?? string.Empty).ToArray()
                : [];

            _entries.Enqueue(new CapturedEntry(
                logLevel,
                formatter(state, exception),
                values,
                exception?.ToString()));
        }
    }

    /// <summary>
    /// Records every call with the poll-cycle number it belongs to. Renewals are numbered by the
    /// claim count already completed plus one, so all calls made between two claims share a cycle.
    /// </summary>
    private sealed class SequencingLeaseService : IAnalysisJobLeaseService
    {
        private readonly object _sync = new();
        private readonly List<LeaseCall> _calls = [];
        private int _claimCalls;
        private LeaseCall[]? _callsAtThirdClaim;

        public Guid JobA { get; } = Guid.NewGuid();

        public Guid JobB { get; } = Guid.NewGuid();

        public HashSet<Guid> FailedRenewals { get; } = [];

        public TaskCompletionSource SecondClaim { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource ThirdClaim { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyList<LeaseCall> Calls
        {
            get
            {
                lock (_sync)
                {
                    return _calls.ToArray();
                }
            }
        }

        /// <summary>
        /// Snapshot of every call recorded before the third claim returned, so assertions are not
        /// influenced by a legitimately later poll cycle running before shutdown finishes.
        /// </summary>
        public IReadOnlyList<LeaseCall> CallsAtThirdClaim
        {
            get
            {
                lock (_sync)
                {
                    return _callsAtThirdClaim ?? [];
                }
            }
        }

        public Task<IReadOnlyList<ClaimedAnalysisJob>> ClaimAsync(
            Guid workerId,
            int batchSize,
            int leaseDurationSeconds,
            CancellationToken cancellationToken)
        {
            int claimNumber;
            lock (_sync)
            {
                claimNumber = ++_claimCalls;
                _calls.Add(new LeaseCall(claimNumber, "claim", Guid.Empty, batchSize));

                if (claimNumber == 3)
                {
                    _callsAtThirdClaim = _calls.ToArray();
                }
            }

            if (claimNumber == 2)
            {
                SecondClaim.TrySetResult();
            }
            else if (claimNumber == 3)
            {
                ThirdClaim.TrySetResult();
            }

            IReadOnlyList<ClaimedAnalysisJob> result = claimNumber switch
            {
                1 => [new ClaimedAnalysisJob(JobA, 1, DateTimeOffset.UtcNow.AddSeconds(leaseDurationSeconds))],
                2 => [new ClaimedAnalysisJob(JobB, 1, DateTimeOffset.UtcNow.AddSeconds(leaseDurationSeconds))],
                _ => [],
            };

            return Task.FromResult(result);
        }

        public Task<bool> RenewAsync(
            Guid jobId,
            Guid workerId,
            int attemptCount,
            int leaseDurationSeconds,
            CancellationToken cancellationToken)
        {
            lock (_sync)
            {
                _calls.Add(new LeaseCall(_claimCalls + 1, "renew", jobId));
            }

            return Task.FromResult(!FailedRenewals.Contains(jobId));
        }

        public Task<bool> ReleaseAsync(
            Guid jobId,
            Guid workerId,
            int attemptCount,
            CancellationToken cancellationToken)
        {
            lock (_sync)
            {
                _calls.Add(new LeaseCall(_claimCalls + 1, "release", jobId));
            }

            return Task.FromResult(true);
        }
    }

    private sealed class GatedLeaseService : IAnalysisJobLeaseService
    {
        private int _claimCalls;

        public TaskCompletionSource FirstClaimEntered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource SecondClaimEntered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Gate { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int ClaimCalls => Volatile.Read(ref _claimCalls);

        public async Task<IReadOnlyList<ClaimedAnalysisJob>> ClaimAsync(
            Guid workerId,
            int batchSize,
            int leaseDurationSeconds,
            CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref _claimCalls);
            if (call == 1)
            {
                FirstClaimEntered.TrySetResult();
            }
            else if (call == 2)
            {
                SecondClaimEntered.TrySetResult();
            }

            await Gate.Task.WaitAsync(cancellationToken);
            return [];
        }

        public Task<bool> RenewAsync(
            Guid jobId,
            Guid workerId,
            int attemptCount,
            int leaseDurationSeconds,
            CancellationToken cancellationToken) => Task.FromResult(false);

        public Task<bool> ReleaseAsync(
            Guid jobId,
            Guid workerId,
            int attemptCount,
            CancellationToken cancellationToken) => Task.FromResult(false);
    }

    private sealed class CancellationBlockingLeaseService : IAnalysisJobLeaseService
    {
        public TaskCompletionSource ClaimEntered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<IReadOnlyList<ClaimedAnalysisJob>> ClaimAsync(
            Guid workerId,
            int batchSize,
            int leaseDurationSeconds,
            CancellationToken cancellationToken)
        {
            ClaimEntered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return [];
        }

        public Task<bool> RenewAsync(
            Guid jobId,
            Guid workerId,
            int attemptCount,
            int leaseDurationSeconds,
            CancellationToken cancellationToken) => Task.FromResult(false);

        public Task<bool> ReleaseAsync(
            Guid jobId,
            Guid workerId,
            int attemptCount,
            CancellationToken cancellationToken) => Task.FromResult(false);
    }

    private sealed class ReleaseThrowingLeaseService : IAnalysisJobLeaseService
    {
        private int _issued;
        private int _releaseCalls;

        public TaskCompletionSource Claimed { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int ReleaseCalls => Volatile.Read(ref _releaseCalls);

        public Task<IReadOnlyList<ClaimedAnalysisJob>> ClaimAsync(
            Guid workerId,
            int batchSize,
            int leaseDurationSeconds,
            CancellationToken cancellationToken)
        {
            if (Interlocked.Exchange(ref _issued, 1) == 0)
            {
                Claimed.TrySetResult();
                return Task.FromResult<IReadOnlyList<ClaimedAnalysisJob>>(
                    [new ClaimedAnalysisJob(Guid.NewGuid(), 1, DateTimeOffset.UtcNow.AddSeconds(leaseDurationSeconds))]);
            }

            return Task.FromResult<IReadOnlyList<ClaimedAnalysisJob>>([]);
        }

        public Task<bool> RenewAsync(
            Guid jobId,
            Guid workerId,
            int attemptCount,
            int leaseDurationSeconds,
            CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<bool> ReleaseAsync(
            Guid jobId,
            Guid workerId,
            int attemptCount,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _releaseCalls);
            throw new InvalidOperationException("Release failed during shutdown.");
        }
    }

    private sealed class CountingScopeFactory : IServiceScopeFactory
    {
        public int Calls;

        public IServiceScope CreateScope()
        {
            Interlocked.Increment(ref Calls);
            throw new InvalidOperationException("The disabled worker must not create a scope.");
        }
    }

    private sealed class ThrowingLeaseService : IAnalysisJobLeaseService
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly List<TimeSpan> _intervals = [];
        private TimeSpan? _lastClaim;
        private int _claimCalls;
        private int _releaseCalls;

        public int ClaimCalls => Volatile.Read(ref _claimCalls);

        public int ReleaseCalls => Volatile.Read(ref _releaseCalls);

        public IReadOnlyList<TimeSpan> Intervals
        {
            get
            {
                lock (_intervals)
                {
                    return _intervals.ToArray();
                }
            }
        }

        public Task<IReadOnlyList<ClaimedAnalysisJob>> ClaimAsync(
            Guid workerId,
            int batchSize,
            int leaseDurationSeconds,
            CancellationToken cancellationToken)
        {
            var now = _clock.Elapsed;
            lock (_intervals)
            {
                if (_lastClaim is { } previous)
                {
                    _intervals.Add(now - previous);
                }

                _lastClaim = now;
            }

            Interlocked.Increment(ref _claimCalls);
            throw new InvalidOperationException("Simulated database outage.");
        }

        public Task<bool> RenewAsync(
            Guid jobId,
            Guid workerId,
            int attemptCount,
            int leaseDurationSeconds,
            CancellationToken cancellationToken) =>
            Task.FromResult(false);

        public Task<bool> ReleaseAsync(
            Guid jobId,
            Guid workerId,
            int attemptCount,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _releaseCalls);
            return Task.FromResult(false);
        }
    }

    private sealed class RecordingLeaseService : IAnalysisJobLeaseService
    {
        private int _issued;
        private int _releaseCalls;

        public TaskCompletionSource Claimed { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int ReleaseCalls => Volatile.Read(ref _releaseCalls);

        public Guid ClaimedJobId { get; } = Guid.NewGuid();

        public int ClaimedAttemptCount { get; } = 1;

        public Guid ReleasedJobId { get; private set; }

        public int ReleasedAttemptCount { get; private set; }

        public CancellationToken? ReleaseToken { get; private set; }

        public Task<IReadOnlyList<ClaimedAnalysisJob>> ClaimAsync(
            Guid workerId,
            int batchSize,
            int leaseDurationSeconds,
            CancellationToken cancellationToken)
        {
            if (Interlocked.Exchange(ref _issued, 1) == 0)
            {
                Claimed.TrySetResult();
                return Task.FromResult<IReadOnlyList<ClaimedAnalysisJob>>(
                    [new ClaimedAnalysisJob(
                        ClaimedJobId,
                        ClaimedAttemptCount,
                        DateTimeOffset.UtcNow.AddSeconds(leaseDurationSeconds))]);
            }

            return Task.FromResult<IReadOnlyList<ClaimedAnalysisJob>>([]);
        }

        public Task<bool> RenewAsync(
            Guid jobId,
            Guid workerId,
            int attemptCount,
            int leaseDurationSeconds,
            CancellationToken cancellationToken) =>
            Task.FromResult(jobId == ClaimedJobId && attemptCount == ClaimedAttemptCount);

        public Task<bool> ReleaseAsync(
            Guid jobId,
            Guid workerId,
            int attemptCount,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _releaseCalls);
            ReleasedJobId = jobId;
            ReleasedAttemptCount = attemptCount;
            ReleaseToken = cancellationToken;
            return Task.FromResult(true);
        }
    }
}
