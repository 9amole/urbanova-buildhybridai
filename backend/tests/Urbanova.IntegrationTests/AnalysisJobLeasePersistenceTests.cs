using System.Reflection;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Urbanova.Application.AnalysisJobs;
using Urbanova.Domain;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.AnalysisJobs;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// URB-JOB-006 analysis worker foundation against the real LocalDB test SQL Server: additive
/// lease schema/index, atomic competing claims, deterministic order, lease fencing, stale
/// recovery, graceful worker shutdown and log secrecy. No executor, pipeline invocation or
/// result production is involved.
/// </summary>
public sealed class AnalysisJobLeasePersistenceTests : IAsyncLifetime
{
    private AppDbContext _db = null!;

    public async Task InitializeAsync()
    {
        _db = NewContext();
        TestApp.AssertResolvedTestDatabase(_db, TestApp.TestDatabase);
        await _db.Database.EnsureDeletedAsync();
        await _db.Database.MigrateAsync();
    }

    public async Task DisposeAsync() => await _db.DisposeAsync();

    private static AppDbContext NewContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(TestApp.ConnectionStringFor(TestApp.TestDatabase),
                sql => sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
            .Options;
        return new AppDbContext(options);
    }

    private static string NewHash() => Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");

    private static async Task<Project> SeedProjectAsync(AppDbContext db, Guid? ownerId = null)
    {
        var project = new Project
        {
            OwnerId = ownerId ?? Guid.NewGuid(),
            Name = "Lease foundation project",
            Status = ProjectStatus.Draft,
        };
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        return project;
    }

    private static async Task<AnalysisJob> SeedJobAsync(
        AppDbContext db,
        Guid projectId,
        string? requestHash = null,
        string? requestJson = null)
    {
        var job = AnalysisJob.Create(
            projectId,
            Guid.NewGuid(),
            requestJson ?? """{"analysis_year":2026}""",
            requestHash ?? NewHash(),
            AnalysisPipelineMode.Proxy,
            false);
        db.AnalysisJobs.Add(job);
        await db.SaveChangesAsync();
        return job;
    }

    private static async Task<List<AnalysisJob>> SeedJobsAsync(
        AppDbContext db,
        Guid projectId,
        int count,
        DateTimeOffset firstCreatedAt,
        string? requestJson = null)
    {
        var jobs = new List<AnalysisJob>(count);

        for (var index = 0; index < count; index++)
        {
            var job = await SeedJobAsync(db, projectId, index.ToString("x64"), requestJson);
            var createdAt = firstCreatedAt.AddMinutes(index);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE [AnalysisJobs]
                SET [CreatedAt] = {createdAt}, [UpdatedAt] = {createdAt}
                WHERE [Id] = {job.Id};
                """);
            jobs.Add(job);
        }

        db.ChangeTracker.Clear();
        return jobs;
    }

    private static Task<IReadOnlyList<ClaimedAnalysisJob>> ClaimAsync(
        AppDbContext db,
        Guid workerId,
        int batchSize = 10,
        int leaseDurationSeconds = 120) =>
        new SqlServerAnalysisJobLeaseService(db)
            .ClaimAsync(workerId, batchSize, leaseDurationSeconds, CancellationToken.None);

    private async Task<AnalysisJob> LoadJobAsync(Guid jobId)
    {
        _db.ChangeTracker.Clear();
        return await _db.AnalysisJobs.AsNoTracking().SingleAsync(job => job.Id == jobId);
    }

    // ----- migration / schema -----

    [Fact]
    public async Task Migration_AddsLeaseColumnsAndWorkerClaimIndex_AndKeepsTheActiveKeyIndex()
    {
        (await _db.Database.GetAppliedMigrationsAsync())
            .Should().Contain(name => name.EndsWith(
                "_AddAnalysisJobLeaseFoundation", StringComparison.Ordinal));

        var columns = await _db.Database
            .SqlQueryRaw<string>("""
                SELECT COLUMN_NAME + '|' + DATA_TYPE + '|' + IS_NULLABLE AS [Value]
                FROM INFORMATION_SCHEMA.COLUMNS
                WHERE TABLE_NAME = 'AnalysisJobs'
                  AND COLUMN_NAME IN ('LeaseOwner', 'LeaseExpiresAt', 'AttemptCount', 'LastAttemptStartedAt')
                """)
            .ToListAsync();

        columns.Should().BeEquivalentTo(
        [
            "AttemptCount|int|NO",
            "LastAttemptStartedAt|datetimeoffset|YES",
            "LeaseExpiresAt|datetimeoffset|YES",
            "LeaseOwner|uniqueidentifier|YES",
        ]);

        var attemptDefault = await _db.Database
            .SqlQueryRaw<string>("""
                SELECT ISNULL(OBJECT_DEFINITION([default_object_id]), '') AS [Value]
                FROM sys.columns
                WHERE [object_id] = OBJECT_ID('AnalysisJobs') AND [name] = 'AttemptCount'
                """)
            .SingleAsync();
        attemptDefault.Should().Contain("0", "attempts start at zero for every existing row");

        var index = await _db.Database
            .SqlQueryRaw<string>("""
                SELECT i.[name] + '|' + ISNULL(i.[filter_definition], '') AS [Value]
                FROM sys.indexes AS i
                WHERE i.[object_id] = OBJECT_ID('AnalysisJobs')
                  AND i.[name] = 'IX_AnalysisJobs_WorkerClaim'
                """)
            .SingleAsync();
        index.Should().StartWith("IX_AnalysisJobs_WorkerClaim|")
            .And.Contain("[Status] IN")
            .And.Contain("(0)")
            .And.Contain("(1)")
            .And.Contain("[ActiveIdempotencyKey] IS NOT NULL");

        var keyColumns = await _db.Database
            .SqlQueryRaw<string>("""
                SELECT c.[name] AS [Value]
                FROM sys.index_columns AS ic
                INNER JOIN sys.columns AS c
                    ON c.[object_id] = ic.[object_id] AND c.[column_id] = ic.[column_id]
                WHERE ic.[object_id] = OBJECT_ID('AnalysisJobs')
                  AND ic.[index_id] = INDEXPROPERTY(
                      OBJECT_ID('AnalysisJobs'), 'IX_AnalysisJobs_WorkerClaim', 'IndexId')
                  AND ic.[is_included_column] = 0
                ORDER BY ic.[key_ordinal]
                """)
            .ToListAsync();
        keyColumns.Should().Equal("Status", "CreatedAt", "Id");

        var includedColumns = await _db.Database
            .SqlQueryRaw<string>("""
                SELECT c.[name] AS [Value]
                FROM sys.index_columns AS ic
                INNER JOIN sys.columns AS c
                    ON c.[object_id] = ic.[object_id] AND c.[column_id] = ic.[column_id]
                WHERE ic.[object_id] = OBJECT_ID('AnalysisJobs')
                  AND ic.[index_id] = INDEXPROPERTY(
                      OBJECT_ID('AnalysisJobs'), 'IX_AnalysisJobs_WorkerClaim', 'IndexId')
                  AND ic.[is_included_column] = 1
                """)
            .ToListAsync();
        includedColumns.Should().Equal("LeaseExpiresAt");

        var activeIndex = await _db.Database
            .SqlQueryRaw<string>("""
                SELECT CAST(i.[is_unique] AS varchar(1)) + '|' + ISNULL(i.[filter_definition], '') AS [Value]
                FROM sys.indexes AS i
                WHERE i.[object_id] = OBJECT_ID('AnalysisJobs')
                  AND i.[name] = 'IX_AnalysisJobs_ActiveIdempotencyKey'
                """)
            .SingleAsync();
        activeIndex.Should().StartWith("1|",
            "the pre-existing active-idempotency index must stay unique");
        activeIndex.Should().Contain("[ActiveIdempotencyKey] IS NOT NULL");
    }

    // ----- atomic claim -----

    [Fact]
    public async Task Claim_ClaimsEligibleJobsInCreatedAtThenIdOrder_WithAFreshLeaseAndAttempt()
    {
        var project = await SeedProjectAsync(_db);
        var jobs = await SeedJobsAsync(
            _db, project.Id, 3, DateTimeOffset.UtcNow.AddMinutes(-10));
        var worker = Guid.NewGuid();
        var beforeFirst = await LoadJobAsync(jobs[0].Id);
        var before = DateTimeOffset.UtcNow;

        var claimed = await ClaimAsync(_db, worker, batchSize: 2);

        claimed.Should().HaveCount(2);
        claimed.Select(job => job.JobId).Should().Equal(
            new[] { jobs[0].Id, jobs[1].Id },
            "claims are FIFO by CreatedAt then Id");
        claimed.Should().OnlyContain(job => job.AttemptCount == 1);
        claimed.Should().OnlyContain(job => job.LeaseExpiresAt > before);
        claimed.Should().OnlyContain(job => job.LeaseExpiresAt <= before.AddSeconds(125));

        var first = await LoadJobAsync(jobs[0].Id);
        first.Status.Should().Be(AnalysisStatus.Running);
        first.LeaseOwner.Should().Be(worker);
        first.AttemptCount.Should().Be(1);
        first.LastAttemptStartedAt.Should().NotBeNull()
            .And.BeOnOrAfter(before.AddSeconds(-1));
        first.LeaseExpiresAt.Should().BeCloseTo(claimed[0].LeaseExpiresAt, TimeSpan.FromMilliseconds(10));
        first.ActiveIdempotencyKey.Should().NotBeNull("claiming preserves the idempotency slot");
        Convert.ToBase64String(first.RowVersion!).Should().NotBe(
            Convert.ToBase64String(beforeFirst.RowVersion!),
            "the atomic claim changes the concurrency token");
        first.UpdatedAt.Should().NotBe(beforeFirst.UpdatedAt,
            "the claim stamps UpdatedAt");

        var third = await LoadJobAsync(jobs[2].Id);
        third.Status.Should().Be(AnalysisStatus.Queued);
        third.LeaseOwner.Should().BeNull();
        third.AttemptCount.Should().Be(0);

        var next = await ClaimAsync(_db, worker);
        next.Should().ContainSingle().Which.JobId.Should().Be(jobs[2].Id,
            "live leased jobs are not claimable again");
        (await ClaimAsync(_db, worker)).Should().BeEmpty();
    }

    [Fact]
    public async Task Claim_SkipsTerminalLegacyAndLiveLeasedJobs_ButRecoversExpiredAndNullLeaseRunningJobs()
    {
        var project = await SeedProjectAsync(_db);
        var workerA = Guid.NewGuid();

        var queued = await SeedJobAsync(_db, project.Id);
        var terminal = await SeedJobAsync(_db, project.Id);
        var legacy = await SeedJobAsync(_db, project.Id);
        var live = await SeedJobAsync(_db, project.Id);
        var expired = await SeedJobAsync(_db, project.Id);
        var nullLease = await SeedJobAsync(_db, project.Id);

        var now = DateTimeOffset.UtcNow;
        var past = now.AddMinutes(-5);
        var future = now.AddMinutes(5);

        await _db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [AnalysisJobs] SET [Status] = {2} WHERE [Id] = {terminal.Id};
            UPDATE [AnalysisJobs] SET [ActiveIdempotencyKey] = NULL WHERE [Id] = {legacy.Id};
            UPDATE [AnalysisJobs]
            SET [Status] = 1, [LeaseOwner] = {workerA}, [LeaseExpiresAt] = {future},
                [AttemptCount] = 1, [LastAttemptStartedAt] = {past}
            WHERE [Id] = {live.Id};
            UPDATE [AnalysisJobs]
            SET [Status] = 1, [LeaseOwner] = {workerA}, [LeaseExpiresAt] = {past},
                [AttemptCount] = 1, [LastAttemptStartedAt] = {past}
            WHERE [Id] = {expired.Id};
            UPDATE [AnalysisJobs]
            SET [Status] = 1, [LeaseOwner] = NULL, [LeaseExpiresAt] = NULL,
                [AttemptCount] = 1, [LastAttemptStartedAt] = {past}
            WHERE [Id] = {nullLease.Id};
            """);
        _db.ChangeTracker.Clear();

        var workerB = Guid.NewGuid();
        var claimed = await ClaimAsync(_db, workerB, batchSize: 10);

        claimed.Select(job => job.JobId).Should().BeEquivalentTo(
            [queued.Id, expired.Id, nullLease.Id],
            "only queued or stale running jobs with an active key are eligible");

        (await LoadJobAsync(queued.Id)).AttemptCount.Should().Be(1);
        (await LoadJobAsync(expired.Id)).AttemptCount.Should().Be(2);
        (await LoadJobAsync(nullLease.Id)).AttemptCount.Should().Be(2);

        var liveAfter = await LoadJobAsync(live.Id);
        liveAfter.LeaseOwner.Should().Be(workerA);
        liveAfter.AttemptCount.Should().Be(1, "a live lease is never stolen");
        liveAfter.Status.Should().Be(AnalysisStatus.Running);

        var terminalAfter = await LoadJobAsync(terminal.Id);
        terminalAfter.Status.Should().Be(AnalysisStatus.Succeeded);
        terminalAfter.LeaseOwner.Should().BeNull();
        terminalAfter.AttemptCount.Should().Be(0);

        var legacyAfter = await LoadJobAsync(legacy.Id);
        legacyAfter.Status.Should().Be(AnalysisStatus.Queued);
        legacyAfter.ActiveIdempotencyKey.Should().BeNull("legacy rows are never claimed");
        legacyAfter.AttemptCount.Should().Be(0);
    }

    [Fact]
    public async Task Claim_CompetingWorkers_NeverClaimTheSameJobTwice()
    {
        const int jobCount = 20;
        const int workerCount = 4;

        var project = await SeedProjectAsync(_db);
        var jobs = await SeedJobsAsync(
            _db, project.Id, jobCount, DateTimeOffset.UtcNow.AddMinutes(-30));

        var workers = Enumerable.Range(0, workerCount).Select(_ => Guid.NewGuid()).ToArray();
        var allReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ready = 0;

        var tasks = workers.Select(async worker =>
        {
            await using var db = NewContext();
            var service = new SqlServerAnalysisJobLeaseService(db);

            if (Interlocked.Increment(ref ready) == workerCount)
            {
                allReady.TrySetResult();
            }

            await release.Task.WaitAsync(TimeSpan.FromSeconds(30));
            return await service.ClaimAsync(worker, 5, 120, CancellationToken.None);
        }).ToArray();

        await allReady.Task.WaitAsync(TimeSpan.FromSeconds(30));
        release.SetResult();

        var results = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(120));
        var allClaims = results.SelectMany(claim => claim).ToList();

        // READPAST may legitimately return fewer rows to a concurrent caller; collect any
        // leftovers sequentially so every job is accounted for exactly once.
        if (allClaims.Count < jobCount)
        {
            await using var db = NewContext();
            var service = new SqlServerAnalysisJobLeaseService(db);
            while (true)
            {
                var remaining = await service.ClaimAsync(
                    Guid.NewGuid(), jobCount, 120, CancellationToken.None);
                if (remaining.Count == 0)
                {
                    break;
                }

                allClaims.AddRange(remaining);
            }
        }

        allClaims.Select(claim => claim.JobId).Should().BeEquivalentTo(
            jobs.Select(job => job.Id),
            "every queued job is claimed exactly once");
        allClaims.Should().OnlyContain(claim => claim.AttemptCount == 1,
            "a second claim of the same job would increment its attempt count");

        _db.ChangeTracker.Clear();
        var persisted = await _db.AnalysisJobs.AsNoTracking().ToListAsync();
        persisted.Should().HaveCount(jobCount);
        persisted.Should().OnlyContain(job => job.Status == AnalysisStatus.Running);
        persisted.Should().OnlyContain(job => job.AttemptCount == 1);
        persisted.Should().OnlyContain(job => job.LeaseOwner != null);
        persisted.Should().OnlyContain(job => job.LeaseExpiresAt != null);
    }

    // ----- renewal / release fencing -----

    [Fact]
    public async Task Renew_ExtendsOnlyTheMatchingLiveLease_AndFencesWrongOwnerAndAttempt()
    {
        var project = await SeedProjectAsync(_db);
        var job = await SeedJobAsync(_db, project.Id);
        var worker = Guid.NewGuid();
        var claimed = (await ClaimAsync(_db, worker, batchSize: 1)).Single();

        var nearExpiry = DateTimeOffset.UtcNow.AddSeconds(30);
        await _db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [AnalysisJobs] SET [LeaseExpiresAt] = {nearExpiry} WHERE [Id] = {job.Id};
            """);

        var service = new SqlServerAnalysisJobLeaseService(_db);

        (await service.RenewAsync(job.Id, Guid.NewGuid(), claimed.AttemptCount, 120, CancellationToken.None))
            .Should().BeFalse("a different owner cannot renew the lease");
        (await service.RenewAsync(job.Id, worker, claimed.AttemptCount + 1, 120, CancellationToken.None))
            .Should().BeFalse("a stale attempt cannot renew the lease");

        var beforeRenew = await LoadJobAsync(job.Id);
        beforeRenew.LeaseExpiresAt.Should()
            .BeCloseTo(nearExpiry, TimeSpan.FromMilliseconds(10),
                "failed renewals leave the lease untouched");

        (await service.RenewAsync(job.Id, worker, claimed.AttemptCount, 120, CancellationToken.None))
            .Should().BeTrue();

        var renewed = await LoadJobAsync(job.Id);
        renewed.LeaseExpiresAt.Should().BeAfter(nearExpiry.AddSeconds(30),
            "the live lease is extended by the configured duration");
        renewed.LeaseOwner.Should().Be(worker);
        renewed.AttemptCount.Should().Be(claimed.AttemptCount);
        Convert.ToBase64String(renewed.RowVersion!).Should().NotBe(
            Convert.ToBase64String(beforeRenew.RowVersion!),
            "a successful renewal changes the concurrency token");
        renewed.UpdatedAt.Should().NotBe(beforeRenew.UpdatedAt,
            "the renewal stamps UpdatedAt");
    }

    [Fact]
    public async Task Renew_RejectsExpiredTerminalAndNullKeyLeases()
    {
        var project = await SeedProjectAsync(_db);
        var job = await SeedJobAsync(_db, project.Id);
        var worker = Guid.NewGuid();
        var claimed = (await ClaimAsync(_db, worker, batchSize: 1)).Single();
        var service = new SqlServerAnalysisJobLeaseService(_db);
        var past = DateTimeOffset.UtcNow.AddMinutes(-1);
        var future = DateTimeOffset.UtcNow.AddMinutes(5);

        await _db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [AnalysisJobs] SET [LeaseExpiresAt] = {past} WHERE [Id] = {job.Id};
            """);
        (await service.RenewAsync(job.Id, worker, claimed.AttemptCount, 120, CancellationToken.None))
            .Should().BeFalse("an expired lease cannot be renewed");

        await _db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [AnalysisJobs]
            SET [LeaseExpiresAt] = {future}, [Status] = {2}
            WHERE [Id] = {job.Id};
            """);
        (await service.RenewAsync(job.Id, worker, claimed.AttemptCount, 120, CancellationToken.None))
            .Should().BeFalse("a terminal job has no live lease");

        await _db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [AnalysisJobs]
            SET [Status] = 1, [ActiveIdempotencyKey] = NULL
            WHERE [Id] = {job.Id};
            """);
        (await service.RenewAsync(job.Id, worker, claimed.AttemptCount, 120, CancellationToken.None))
            .Should().BeFalse("a job without an active key is never leased");
    }

    [Fact]
    public async Task Release_ReturnsTheMatchingLiveLeaseToQueued_AndPreservesAttemptState()
    {
        var project = await SeedProjectAsync(_db);
        var job = await SeedJobAsync(_db, project.Id);
        var worker = Guid.NewGuid();
        var claimed = (await ClaimAsync(_db, worker, batchSize: 1)).Single();
        var service = new SqlServerAnalysisJobLeaseService(_db);

        (await service.ReleaseAsync(job.Id, Guid.NewGuid(), claimed.AttemptCount, CancellationToken.None))
            .Should().BeFalse("a different owner cannot release the lease");
        (await service.ReleaseAsync(job.Id, worker, claimed.AttemptCount + 1, CancellationToken.None))
            .Should().BeFalse("a stale attempt cannot release the lease");

        var untouched = await LoadJobAsync(job.Id);
        untouched.LeaseOwner.Should().Be(worker);
        untouched.LeaseExpiresAt.Should().NotBeNull();

        var beforeRelease = await LoadJobAsync(job.Id);

        (await service.ReleaseAsync(job.Id, worker, claimed.AttemptCount, CancellationToken.None))
            .Should().BeTrue();

        var released = await LoadJobAsync(job.Id);
        released.Status.Should().Be(AnalysisStatus.Queued,
            "a graceful release returns the job to the queue");
        released.LeaseOwner.Should().BeNull();
        released.LeaseExpiresAt.Should().BeNull();
        released.AttemptCount.Should().Be(claimed.AttemptCount);
        released.LastAttemptStartedAt.Should().Be(beforeRelease.LastAttemptStartedAt,
            "release preserves the attempt history");
        released.ActiveIdempotencyKey.Should().NotBeNull(
            "release keeps the active idempotency slot; only a terminal transition clears it");

        (await service.ReleaseAsync(job.Id, worker, claimed.AttemptCount, CancellationToken.None))
            .Should().BeFalse("the lease is already released");

        var workerB = Guid.NewGuid();
        var reclaimResults = await ClaimAsync(_db, workerB, batchSize: 1);
        reclaimResults.Should().ContainSingle("a released job is immediately claimable again");
        var reclaimed = reclaimResults.Single();
        reclaimed.JobId.Should().Be(job.Id, "the released job is reused, never duplicated");
        reclaimed.AttemptCount.Should().Be(claimed.AttemptCount + 1,
            "the reclaim increments the attempt exactly once");

        var running = await LoadJobAsync(job.Id);
        running.Status.Should().Be(AnalysisStatus.Running);
        running.LeaseOwner.Should().Be(workerB);
        running.AttemptCount.Should().Be(claimed.AttemptCount + 1);
        running.ActiveIdempotencyKey.Should().Be(released.ActiveIdempotencyKey,
            "the idempotency slot survives release and reclaim");
    }

    [Fact]
    public async Task Release_RejectsExpiredAndTerminalLeases()
    {
        var project = await SeedProjectAsync(_db);
        var job = await SeedJobAsync(_db, project.Id);
        var worker = Guid.NewGuid();
        var claimed = (await ClaimAsync(_db, worker, batchSize: 1)).Single();
        var service = new SqlServerAnalysisJobLeaseService(_db);
        var past = DateTimeOffset.UtcNow.AddMinutes(-1);
        var future = DateTimeOffset.UtcNow.AddMinutes(5);

        await _db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [AnalysisJobs] SET [LeaseExpiresAt] = {past} WHERE [Id] = {job.Id};
            """);
        (await service.ReleaseAsync(job.Id, worker, claimed.AttemptCount, CancellationToken.None))
            .Should().BeFalse("an expired lease is not live");

        var expired = await LoadJobAsync(job.Id);
        expired.LeaseOwner.Should().Be(worker, "a rejected release never clears the lease");
        expired.LeaseExpiresAt.Should().BeCloseTo(past, TimeSpan.FromMilliseconds(10));

        await _db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [AnalysisJobs]
            SET [Status] = {2}, [LeaseExpiresAt] = {future}
            WHERE [Id] = {job.Id};
            """);
        (await service.ReleaseAsync(job.Id, worker, claimed.AttemptCount, CancellationToken.None))
            .Should().BeFalse("a terminal job has no live lease");
    }

    [Fact]
    public async Task StaleRecovery_ReclaimsAnExpiredLease_AndFencesTheOldOwner()
    {
        var project = await SeedProjectAsync(_db);
        var job = await SeedJobAsync(_db, project.Id);
        var workerA = Guid.NewGuid();
        var workerB = Guid.NewGuid();
        var service = new SqlServerAnalysisJobLeaseService(_db);

        var first = (await ClaimAsync(_db, workerA, batchSize: 1)).Single();
        var past = DateTimeOffset.UtcNow.AddMinutes(-1);
        await _db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE [AnalysisJobs] SET [LeaseExpiresAt] = {past} WHERE [Id] = {job.Id};
            """);

        var recovered = (await ClaimAsync(_db, workerB, batchSize: 1)).Single();

        recovered.JobId.Should().Be(job.Id);
        recovered.AttemptCount.Should().Be(first.AttemptCount + 1);
        var persisted = await LoadJobAsync(job.Id);
        persisted.LeaseOwner.Should().Be(workerB);
        persisted.AttemptCount.Should().Be(2);

        (await service.RenewAsync(job.Id, workerA, first.AttemptCount, 120, CancellationToken.None))
            .Should().BeFalse("the superseded owner can no longer renew");
        (await service.ReleaseAsync(job.Id, workerA, first.AttemptCount, CancellationToken.None))
            .Should().BeFalse("the superseded owner can no longer release");
        (await service.RenewAsync(job.Id, workerB, recovered.AttemptCount, 120, CancellationToken.None))
            .Should().BeTrue();
        (await service.ReleaseAsync(job.Id, workerB, recovered.AttemptCount, CancellationToken.None))
            .Should().BeTrue();
    }

    // ----- worker behavior -----

    [Fact]
    public async Task Worker_Enabled_ClaimsOnlyBatchSize_AndReturnsLeasesToQueuedOnShutdown()
    {
        var jsonSentinel = Guid.NewGuid().ToString("N");
        var project = await SeedProjectAsync(_db);
        var jobs = await SeedJobsAsync(
            _db, project.Id, 3, DateTimeOffset.UtcNow.AddMinutes(-3),
            requestJson: $"{{\"sentinel\":\"{jsonSentinel}\"}}");

        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(options => options.UseSqlServer(
            TestApp.ConnectionStringFor(TestApp.TestDatabase),
            sql => sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName)));
        services.AddScoped<IAnalysisJobLeaseService, SqlServerAnalysisJobLeaseService>();
        await using var provider = services.BuildServiceProvider();

        var logs = new CapturingLoggerProvider();
        var loggerFactory = new CapturingLoggerFactory(logs);
        var worker = new AnalysisJobWorker(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new AnalysisWorkerOptions
            {
                Enabled = true,
                PollIntervalSeconds = 1,
                LeaseDurationSeconds = 15,
                BatchSize = 2,
            }),
            loggerFactory.CreateLogger<AnalysisJobWorker>());

        var workerId = (Guid)typeof(AnalysisJobWorker)
            .GetField("_workerId", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(worker)!;

        await worker.StartAsync(CancellationToken.None);

        var leasedOwners = Array.Empty<Guid>();
        var deadline = DateTimeOffset.UtcNow.AddSeconds(15);
        while (true)
        {
            await using var check = NewContext();
            var states = await check.AnalysisJobs.AsNoTracking()
                .Select(job => new
                {
                    job.Status,
                    job.LeaseOwner,
                    job.LeaseExpiresAt,
                    job.AttemptCount,
                })
                .ToListAsync();

            if (states.Count(job => job.Status == AnalysisStatus.Running
                    && job.LeaseOwner is not null
                    && job.LeaseExpiresAt is not null) == 2)
            {
                leasedOwners = states
                    .Where(job => job.LeaseOwner is not null)
                    .Select(job => job.LeaseOwner!.Value)
                    .Distinct()
                    .ToArray();
                break;
            }

            if (DateTimeOffset.UtcNow >= deadline)
            {
                throw new TimeoutException("The worker did not claim two jobs in time.");
            }

            await Task.Delay(50);
        }

        await worker.StopAsync(CancellationToken.None);

        leasedOwners.Should().Contain(workerId,
            "the hosted worker owns the leases it claimed");

        _db.ChangeTracker.Clear();
        var persisted = await _db.AnalysisJobs.AsNoTracking().ToListAsync();
        persisted.Should().HaveCount(3);
        persisted.Should().OnlyContain(job => job.Status == AnalysisStatus.Queued,
            "graceful shutdown returns every held lease to the queue");
        persisted.Count(job => job.AttemptCount == 1).Should().Be(2,
            "BatchSize bounded the active set while the worker ran");
        persisted.Count(job => job.AttemptCount == 0).Should().Be(1);
        persisted.Where(job => job.AttemptCount == 1).Should().OnlyContain(job =>
            job.LeaseOwner == null && job.LeaseExpiresAt == null
            && job.ActiveIdempotencyKey != null,
            "released jobs keep the active idempotency slot but no lease");
        persisted.Should().OnlyContain(job =>
            job.Status != AnalysisStatus.Succeeded && job.Status != AnalysisStatus.Failed,
            "the foundation never advances a job to a terminal state");
        (await _db.AnalysisJobResults.CountAsync()).Should().Be(0,
            "the foundation never writes a result");
        (await _db.AnalysisRuns.CountAsync()).Should().Be(0,
            "the legacy analysis graph stays untouched");

        logs.Entries.Should().Contain(entry =>
            entry.Message.Contains("claimed", StringComparison.OrdinalIgnoreCase),
            "the worker's normal claim log is captured");

        var loggedText = logs.Entries.SelectMany(entry => entry.AllText()).ToArray();
        var forbidden = new List<string>
        {
            jsonSentinel,
            TestApp.ConnectionStringFor(TestApp.TestDatabase),
            TestApp.LocalDbServer,
            TestApp.TestDatabase,
            "UPDATE [AnalysisJobs]",
            "UPDLOCK",
            "READPAST",
            "SYSUTCDATETIME",
            "OUTPUT inserted.",
            "@workerId",
            "@batchSize",
            "@leaseSeconds",
            "@jobId",
            "@attemptCount",
        };

        foreach (var job in jobs)
        {
            forbidden.Add(job.RequestHash!);
            forbidden.Add(job.ActiveIdempotencyKey!);
        }

        foreach (var owner in leasedOwners.Append(workerId).Distinct())
        {
            forbidden.Add(owner.ToString("D"));
            forbidden.Add(owner.ToString("N"));
            forbidden.Add(owner.ToString("B"));
        }

        loggedText.Should().NotContain(text =>
            forbidden.Any(secret => text.Contains(secret, StringComparison.OrdinalIgnoreCase)),
            "worker logs never contain payloads, hashes, idempotency keys, lease owners, " +
            "connection details or SQL text/parameters");
    }
}
