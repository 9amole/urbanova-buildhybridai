using System.Data.Common;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Application.AnalysisJobs;
using Urbanova.Application.PipelineIntegration;
using Urbanova.Domain;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.AnalysisJobs;
using Urbanova.Infrastructure.Auth.Ownership;
using Urbanova.Infrastructure.Persistence;
using Urbanova.Infrastructure.Projects;

namespace Urbanova.IntegrationTests;

/// <summary>
/// PR-2 async analysis persistence foundation against the real LocalDB test SQL Server:
/// migration-created schema, SQL types, FK/delete behavior, one-to-zero-or-one result
/// cardinality, RowVersion, project-cleanup integration and the project index. No endpoints,
/// workers, pipeline adapters or transport are involved.
/// </summary>
[Collection(IntegrationDbCollection.Name)]
public sealed class AnalysisJobPersistenceTests : IntegrationDbTestBase
{
    private AppDbContext _db = null!;

    public AnalysisJobPersistenceTests(IntegrationDbFixture fixture) : base(fixture)
    {
    }

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(TestApp.ConnectionStringFor(TestApp.TestDatabase),
                sql => sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
            .Options;
        _db = new AppDbContext(options);
        TestApp.AssertResolvedTestDatabase(_db, TestApp.TestDatabase);
    }

    public override async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await base.DisposeAsync();
    }

    /// <summary>Minimal non-scientific payload: persistence behavior only (never production data).</summary>
    private const string Payload = """{"zones":[]}""";

    private static AnalysisJobResult NewResult(Guid jobId) =>
        AnalysisJobResult.Create(jobId, Payload, new string('a', 64), Payload.Length);

    private static async Task<Project> SeedProjectAsync(AppDbContext db, Guid? ownerId = null)
    {
        var project = new Project
        {
            OwnerId = ownerId ?? Guid.NewGuid(),
            Name = "Async Job Project",
            Status = ProjectStatus.Draft,
        };
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        return project;
    }

    private static async Task<AnalysisJob> SeedJobAsync(
        AppDbContext db,
        Guid projectId,
        Guid? requestedByUserId = null,
        string? requestHash = null)
    {
        var job = AnalysisJob.Create(
            projectId,
            requestedByUserId ?? Guid.NewGuid(),
            """{"analysis_year":2026}""",
            requestHash ?? new string('a', 64),
            AnalysisPipelineMode.Proxy,
            false);
        db.AnalysisJobs.Add(job);
        await db.SaveChangesAsync();
        return job;
    }

    // ----- schema -----

    [Fact]
    public async Task Migration_AppliesOnFreshDatabase_CreatesTablesAndProjectIndex()
    {
        (await _db.Database.GetAppliedMigrationsAsync())
            .Should().Contain(name => name.EndsWith("_AddAsyncAnalysisJobPersistence", StringComparison.Ordinal))
            .And.Contain(name => name.EndsWith("_AddAnalysisJobSubmissionIdempotency", StringComparison.Ordinal));

        var tables = await _db.Database
            .SqlQueryRaw<string>(
                "SELECT TABLE_NAME AS [Value] FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_TYPE = 'BASE TABLE'")
            .ToListAsync();
        tables.Should().Contain("AnalysisJobs").And.Contain("AnalysisJobResults");

        var indexCount = await _db.Database
            .SqlQueryRaw<int>(
                "SELECT COUNT(*) AS [Value] FROM sys.indexes " +
                "WHERE name = 'IX_AnalysisJobs_ProjectId' AND object_id = OBJECT_ID('AnalysisJobs')")
            .SingleAsync();
        indexCount.Should().Be(1);

        var activeIndex = await _db.Database
            .SqlQueryRaw<string>(
                "SELECT ISNULL([filter_definition], '') AS [Value] FROM sys.indexes " +
                "WHERE name = 'IX_AnalysisJobs_ActiveIdempotencyKey' AND object_id = OBJECT_ID('AnalysisJobs')")
            .SingleAsync();
        activeIndex.Should().Contain("[ActiveIdempotencyKey] IS NOT NULL");
    }

    [Fact]
    public async Task Schema_UsesExpectedSqlTypes()
    {
        var columns = await _db.Database
            .SqlQueryRaw<string>(
                "SELECT COLUMN_NAME + '|' + DATA_TYPE + '|' + ISNULL(CAST(CHARACTER_MAXIMUM_LENGTH AS varchar(10)), '') AS [Value] " +
                "FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'AnalysisJobResults'")
            .ToListAsync();

        columns.Should().Contain("PayloadJson|nvarchar|-1");
        columns.Should().Contain("PayloadHash|nchar|64");
        columns.Should().Contain("SizeBytes|bigint|");
        columns.Should().Contain("CreatedAt|datetimeoffset|");

        var jobColumns = await _db.Database
            .SqlQueryRaw<string>(
                "SELECT COLUMN_NAME + '|' + DATA_TYPE + '|' + ISNULL(CAST(CHARACTER_MAXIMUM_LENGTH AS varchar(10)), '') AS [Value] " +
                "FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'AnalysisJobs'")
            .ToListAsync();

        jobColumns.Should().Contain("RequestedByUserId|uniqueidentifier|");
        jobColumns.Should().Contain("RequestJson|nvarchar|-1");
        jobColumns.Should().Contain("RequestHash|nchar|64");
        jobColumns.Should().Contain("PipelineMode|int|");
        jobColumns.Should().Contain("ClipToBoundary|bit|");
        jobColumns.Should().Contain("ActiveIdempotencyKey|nchar|64");
    }

    [Fact]
    public async Task Migration_BackfillsLegacyJobs_WithoutDeletingRowsOrAssigningAnActiveKey()
    {
        // Rebuild at the previous analysis-job migration, insert a pre-submission legacy job,
        // then apply this PR's migration and verify the row survives with a safe backfill.
        await _db.Database.EnsureDeletedAsync();
        await _db.Database.MigrateAsync("20261018194901_AddAsyncAnalysisJobPersistence");

        var ownerId = Guid.NewGuid();
        var projectId = Guid.NewGuid();
        var jobId = Guid.NewGuid();
        var createdAt = new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);

        await _db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO [Projects] ([Id], [OwnerId], [Name], [Status], [CreatedAt], [UpdatedAt])
            VALUES ({projectId}, {ownerId}, {"Legacy project"}, {0}, {createdAt}, {createdAt});

            INSERT INTO [AnalysisJobs] ([Id], [ProjectId], [Status], [CreatedAt], [UpdatedAt])
            VALUES ({jobId}, {projectId}, {0}, {createdAt}, {createdAt});
            """);

        await _db.Database.MigrateAsync();
        _db.ChangeTracker.Clear();

        var legacy = await _db.AnalysisJobs.SingleAsync(job => job.Id == jobId);
        legacy.ProjectId.Should().Be(projectId);
        legacy.RequestedByUserId.Should().Be(ownerId, "legacy jobs are attributed to the project owner");
        legacy.RequestJson.Should().Be("{}");
        legacy.RequestHash.Should().Be(new string('0', 64));
        legacy.PipelineMode.Should().Be(AnalysisPipelineMode.Proxy);
        legacy.ClipToBoundary.Should().BeFalse();
        legacy.ActiveIdempotencyKey.Should().BeNull("legacy rows must not block a new submission");
        legacy.Status.Should().Be(AnalysisStatus.Queued, "the legacy status is preserved");
    }

    [Fact]
    public async Task ActiveIdempotencyKey_IsUniqueWhileQueuedOrRunning()
    {
        var ownerId = Guid.NewGuid();
        var project = await SeedProjectAsync(_db, ownerId);
        var projectId = project.Id;
        var hash = new string('c', 64);

        var first = await SeedJobAsync(_db, projectId, ownerId, hash);
        _db.ChangeTracker.Clear();

        _db.AnalysisJobs.Add(AnalysisJob.Create(
            projectId, ownerId, """{"analysis_year":2026}""", hash, AnalysisPipelineMode.Proxy, false));

        var act = () => _db.SaveChangesAsync();
        await act.Should().ThrowAsync<DbUpdateException>(
            "the filtered unique index enforces one active job per user + project + request hash");
    }

    [Fact]
    public async Task ActiveIdempotencyKey_IsReleasedAfterTerminalTransition()
    {
        var ownerId = Guid.NewGuid();
        var project = await SeedProjectAsync(_db, ownerId);
        var projectId = project.Id;
        var hash = new string('d', 64);

        var first = await SeedJobAsync(_db, projectId, ownerId, hash);
        first.MarkSucceeded();
        await _db.SaveChangesAsync();

        _db.ChangeTracker.Clear();
        var second = await SeedJobAsync(_db, projectId, ownerId, hash);

        second.Id.Should().NotBe(first.Id);
        second.ActiveIdempotencyKey.Should().NotBeNull();
        (await _db.AnalysisJobs.CountAsync(job => job.ProjectId == projectId)).Should().Be(2);
    }

    // ----- durable submission service -----

    private static AppDbContext NewContext(params IInterceptor[] interceptors)
    {
        var builder = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(TestApp.ConnectionStringFor(TestApp.TestDatabase),
                sql => sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName));

        if (interceptors.Length > 0)
        {
            builder.AddInterceptors(interceptors);
        }

        return new AppDbContext(builder.Options);
    }

    private static AnalysisPipelineMode ToDomainMode(AiPipelineMode mode) => mode switch
    {
        AiPipelineMode.Proxy => AnalysisPipelineMode.Proxy,
        AiPipelineMode.Satellite => AnalysisPipelineMode.Satellite,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), "Pipeline mode must be a defined value."),
    };

    private static AnalysisJobSubmissionRequest NewSubmission(
        Guid projectId,
        Guid userId,
        AiPipelineMode mode = AiPipelineMode.Proxy,
        bool clipToBoundary = false)
    {
        using var boundary = JsonDocument.Parse(
            """{"type":"Feature","properties":{},"geometry":{"type":"Polygon","coordinates":[[[31.45,30.02],[31.50,30.02],[31.50,30.06],[31.45,30.06],[31.45,30.02]]]}}""");

        var effective = new PipelineAnalysisEffectiveRequest
        {
            SiteGeoJson = boundary.RootElement.Clone(),
            GridResolutionM = 30,
            AnalysisYear = 2025,
            AnalysisMonth = 6,
            ClipToBoundary = clipToBoundary,
        };
        var options = new AiPipelineOptions { Mode = mode };
        var invocation = PipelineRequestMapper.Map(
            PipelineAnalysisExecutionRequest.Create(projectId, projectName: null, effective, options));

        return AnalysisJobSubmissionRequest.Create(projectId, userId, invocation, mode);
    }

    /// <summary>
    /// Builds an isolated submission scope against the guarded test database: one DI scope and
    /// one <see cref="AppDbContext"/> per concurrent caller, matching a real request scope.
    /// </summary>
    private static ServiceProvider NewSubmissionProvider()
    {
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(options => options.UseSqlServer(
            TestApp.ConnectionStringFor(TestApp.TestDatabase),
            sql => sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName)));
        services.AddScoped<IAnalysisJobSubmissionService, AnalysisJobSubmissionService>();
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task SubmissionService_ConcurrentIdenticalRequests_ReturnOneJobAndOneInsert()
    {
        const int concurrency = 12;

        var ownerId = Guid.NewGuid();
        var project = await SeedProjectAsync(_db, ownerId);
        var request = NewSubmission(project.Id, ownerId);

        await using var provider = NewSubmissionProvider();

        // A strict two-phase barrier: every caller creates its own scope/context and increments
        // the ready count before awaiting the release. Only the last caller to become ready opens
        // the gate, so no submission can start its first query while another is still starting.
        var allReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readyCount = 0;
        var inFlight = 0;
        var maxInFlight = 0;

        var tasks = Enumerable.Range(0, concurrency).Select(async _ =>
        {
            await using var scope = provider.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<IAnalysisJobSubmissionService>();

            if (Interlocked.Increment(ref readyCount) == concurrency)
            {
                allReady.TrySetResult();
            }

            await release.Task.WaitAsync(TimeSpan.FromSeconds(30));

            var current = Interlocked.Increment(ref inFlight);
            var observed = Volatile.Read(ref maxInFlight);
            while (current > observed
                && Interlocked.CompareExchange(ref maxInFlight, current, observed) != observed)
            {
                observed = Volatile.Read(ref maxInFlight);
            }

            try
            {
                return await service.SubmitAsync(request, CancellationToken.None);
            }
            finally
            {
                Interlocked.Decrement(ref inFlight);
            }
        }).ToArray();

        // A sequential runner would never complete this gate before the timeout.
        await allReady.Task.WaitAsync(TimeSpan.FromSeconds(30));
        release.SetResult();

        var results = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(120));

        results.Should().HaveCount(concurrency);
        maxInFlight.Should().BeGreaterThan(1,
            "the gate releases every submission together; a serialized runner would never overlap");
        results.Select(result => result.JobId).Distinct().Should().ContainSingle(
            "the filtered unique index makes one active job the only database winner");
        results.Count(result => result.WasCreated).Should().Be(1,
            "exactly one caller owns the insert; every other caller recovered the winner");
        results.Should().OnlyContain(result => result.Status == AnalysisJobStatusMapper.Queued,
            "a submission never advances the job or leaks a SQL error as a result");

        _db.ChangeTracker.Clear();
        var persisted = await _db.AnalysisJobs.SingleAsync();
        persisted.Id.Should().Be(results[0].JobId);
        persisted.Status.Should().Be(AnalysisStatus.Queued);
        (await _db.AnalysisJobResults.CountAsync()).Should().Be(0,
            "submission persists the queued job only, never a result");
        (await _db.AnalysisRuns.CountAsync()).Should().Be(0,
            "the legacy analysis graph is untouched by durable submission");
    }

    [Fact]
    public async Task SubmissionService_LosingConcurrentInsert_RecoversByRequeryingTheCommittedWinner()
    {
        var ownerId = Guid.NewGuid();
        var project = await SeedProjectAsync(_db, ownerId);
        var request = NewSubmission(project.Id, ownerId);
        var activeKey = AnalysisJob.ComputeActiveIdempotencyKey(
            request.RequestedByUserId, request.ProjectId, request.RequestHash);

        // The winner is committed by an independent context exactly when the losing service
        // reaches SaveChanges: after its initial active-key read returned null, immediately
        // before its INSERT. The collision therefore always happens, and the winner cannot have
        // been visible to the initial read.
        var winner = new WinnerBeforeSaveInterceptor(
            TestApp.ConnectionStringFor(TestApp.TestDatabase),
            request.ProjectId,
            request.RequestedByUserId,
            request.RequestJson,
            request.RequestHash,
            ToDomainMode(request.PipelineMode),
            request.ClipToBoundary);
        var reads = new ActiveKeyReadCounter();

        await using var loserDb = NewContext(winner, reads);
        TestApp.AssertResolvedTestDatabase(loserDb, TestApp.TestDatabase);

        var result = await new AnalysisJobSubmissionService(loserDb)
            .SubmitAsync(request, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(60));

        winner.WinnerId.Should().HaveValue("the loser must reach its insert for the race to be exercised");
        result.JobId.Should().Be(winner.WinnerId!.Value);
        result.Status.Should().Be(AnalysisJobStatusMapper.Queued);
        result.WasCreated.Should().BeFalse("the losing insert must return the committed winner");
        reads.Count.Should().Be(2,
            "one read before the insert and one after the collision prove the recovery re-query");
        loserDb.ChangeTracker.Entries<AnalysisJob>().Should().BeEmpty(
            "the failed insert must be cleared from the change tracker before recovery");

        _db.ChangeTracker.Clear();
        var persisted = await _db.AnalysisJobs.SingleAsync(job => job.ActiveIdempotencyKey == activeKey);
        persisted.Id.Should().Be(result.JobId);
        persisted.Status.Should().Be(AnalysisStatus.Queued);
        (await _db.AnalysisJobs.CountAsync()).Should().Be(1, "no duplicate active row may survive");
        (await _db.AnalysisJobResults.CountAsync()).Should().Be(0);
        (await _db.AnalysisRuns.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task SubmissionService_UnrelatedUniqueViolation_PropagatesInsteadOfReplaying()
    {
        var ownerId = Guid.NewGuid();
        var project = await SeedProjectAsync(_db, ownerId);
        var request = NewSubmission(project.Id, ownerId);

        // A pre-existing row owns the primary key the submission is forced to reuse. Its active
        // key is unrelated, so the initial read still finds no winner and the failing insert
        // raises a primary-key violation (2627), not an active-idempotency collision.
        var occupiedId = Guid.NewGuid();
        var occupant = AnalysisJob.Create(
            project.Id, Guid.NewGuid(), """{"analysis_year":2026}""", new string('e', 64),
            AnalysisPipelineMode.Proxy, false);
        occupant.Id = occupiedId;
        _db.AnalysisJobs.Add(occupant);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var forceId = new ForceJobIdInterceptor(occupiedId);
        await using var db = NewContext(forceId);
        TestApp.AssertResolvedTestDatabase(db, TestApp.TestDatabase);

        var act = () => new AnalysisJobSubmissionService(db)
            .SubmitAsync(request, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(60));

        await act.Should().ThrowAsync<DbUpdateException>(
            "only a collision on IX_AnalysisJobs_ActiveIdempotencyKey is recoverable");
        forceId.Rewritten.Should().BeTrue("the insert must actually reach the database");

        _db.ChangeTracker.Clear();
        (await _db.AnalysisJobs.CountAsync()).Should().Be(1,
            "the propagated failure must not persist a second row");
    }

    [Fact]
    public async Task SubmissionService_Repair_DoesNotClearKeyFromAJobThatBecameActive()
    {
        var ownerId = Guid.NewGuid();
        var project = await SeedProjectAsync(_db, ownerId);
        var request = NewSubmission(project.Id, ownerId);

        // Defensive-repair fixture: a terminal status still holding the active slot. The gate then
        // moves the persisted row back to queued between the service's read and the conditional
        // update, which is the exact race the status predicate must survive.
        var corrupt = AnalysisJob.Create(
            request.ProjectId, request.RequestedByUserId, request.RequestJson,
            request.RequestHash, ToDomainMode(request.PipelineMode), request.ClipToBoundary);
        _db.AnalysisJobs.Add(corrupt);
        await _db.SaveChangesAsync();
        _db.Entry(corrupt).Property(job => job.Status).CurrentValue = AnalysisStatus.Succeeded;
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var gate = new RepairUpdateGate();
        await using var db = NewContext(gate);
        TestApp.AssertResolvedTestDatabase(db, TestApp.TestDatabase);

        var submission = new AnalysisJobSubmissionService(db)
            .SubmitAsync(request, CancellationToken.None);
        await gate.Entered.WaitAsync(TimeSpan.FromSeconds(30));

        // The service read the terminal status and is paused before its set-based repair.
        _db.ChangeTracker.Clear();
        var active = await _db.AnalysisJobs.SingleAsync(job => job.Id == corrupt.Id);
        _db.Entry(active).Property(job => job.Status).CurrentValue = AnalysisStatus.Queued;
        await _db.SaveChangesAsync();

        gate.Release();

        var result = await submission.WaitAsync(TimeSpan.FromSeconds(60));

        result.JobId.Should().Be(corrupt.Id, "the still-active row remains the idempotency winner");
        result.WasCreated.Should().BeFalse("a live active job is never replaced");
        result.Status.Should().Be(AnalysisJobStatusMapper.Queued);

        _db.ChangeTracker.Clear();
        var persisted = await _db.AnalysisJobs.SingleAsync(job => job.Id == corrupt.Id);
        persisted.Status.Should().Be(AnalysisStatus.Queued);
        persisted.ActiveIdempotencyKey.Should().NotBeNull(
            "the repair must never clear the key from a queued/running job");
        (await _db.AnalysisJobs.CountAsync()).Should().Be(1,
            "the service must reuse the active row instead of inserting a replacement");
    }

    [Fact]
    public async Task SubmissionService_ReusesOnlyActiveJobs_AndCreatesAgainAfterTerminal()
    {
        var ownerId = Guid.NewGuid();
        var project = await SeedProjectAsync(_db, ownerId);
        var request = NewSubmission(project.Id, ownerId);

        var first = await new AnalysisJobSubmissionService(_db).SubmitAsync(request, CancellationToken.None);
        var replay = await new AnalysisJobSubmissionService(_db).SubmitAsync(request, CancellationToken.None);

        first.WasCreated.Should().BeTrue();
        replay.WasCreated.Should().BeFalse();
        replay.JobId.Should().Be(first.JobId);

        _db.ChangeTracker.Clear();
        var finished = await _db.AnalysisJobs.SingleAsync(job => job.Id == first.JobId);
        finished.MarkSucceeded();
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var afterTerminal = await new AnalysisJobSubmissionService(_db)
            .SubmitAsync(request, CancellationToken.None);

        afterTerminal.WasCreated.Should().BeTrue("terminal jobs are never reused");
        afterTerminal.JobId.Should().NotBe(first.JobId);
        (await _db.AnalysisJobs.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task SubmissionService_PersistsSatelliteModeAndClipFlag()
    {
        var ownerId = Guid.NewGuid();
        var project = await SeedProjectAsync(_db, ownerId);
        var request = NewSubmission(project.Id, ownerId, AiPipelineMode.Satellite, clipToBoundary: true);

        var accepted = await new AnalysisJobSubmissionService(_db)
            .SubmitAsync(request, CancellationToken.None);

        _db.ChangeTracker.Clear();
        var persisted = await _db.AnalysisJobs.SingleAsync(job => job.Id == accepted.JobId);
        persisted.PipelineMode.Should().Be(AnalysisPipelineMode.Satellite);
        persisted.ClipToBoundary.Should().BeTrue(
            "the validated public flag is captured separately from the Python body");
        persisted.RequestHash.Should().Be(request.RequestHash);
        persisted.RequestJson.Should().Be(request.RequestJson);
    }

    // ----- persist / FK behavior -----

    [Fact]
    public async Task Job_CanBePersisted_ForRealProject()
    {
        var project = await SeedProjectAsync(_db);
        var job = await SeedJobAsync(_db, project.Id);

        _db.ChangeTracker.Clear();
        var loaded = await _db.AnalysisJobs.SingleAsync(j => j.Id == job.Id);
        loaded.ProjectId.Should().Be(project.Id);
        loaded.Status.Should().Be(AnalysisStatus.Queued);
        loaded.RowVersion.Should().NotBeNull("SQL Server assigns the rowversion on insert");
    }

    [Fact]
    public async Task Job_WithoutMatchingProject_FailsForeignKey()
    {
        _db.AnalysisJobs.Add(AnalysisJob.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            """{"analysis_year":2026}""",
            new string('a', 64),
            AnalysisPipelineMode.Proxy,
            false));

        var act = () => _db.SaveChangesAsync();
        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task Result_CanBePersisted_ForExistingJob()
    {
        var project = await SeedProjectAsync(_db);
        var job = await SeedJobAsync(_db, project.Id);

        _db.AnalysisJobResults.Add(NewResult(job.Id));
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var loaded = await _db.AnalysisJobResults.SingleAsync();
        loaded.JobId.Should().Be(job.Id);
        loaded.PayloadJson.Should().Be(Payload);
        loaded.PayloadHash.Should().Be(new string('a', 64));
        loaded.SizeBytes.Should().Be(Payload.Length);
        loaded.CreatedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(2));
    }

    [Fact]
    public async Task Result_WithoutMatchingJob_FailsForeignKey()
    {
        _db.AnalysisJobResults.Add(NewResult(Guid.NewGuid()));

        var act = () => _db.SaveChangesAsync();
        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task SecondResult_ForSameJob_IsRejected_ByPrimaryKey()
    {
        var project = await SeedProjectAsync(_db);
        var job = await SeedJobAsync(_db, project.Id);

        _db.AnalysisJobResults.Add(NewResult(job.Id));
        await _db.SaveChangesAsync();

        // 1:0..1 is enforced by using the job id as the results primary key.
        _db.ChangeTracker.Clear();
        _db.AnalysisJobResults.Add(NewResult(job.Id));

        var act = () => _db.SaveChangesAsync();
        await act.Should().ThrowAsync<DbUpdateException>();
    }

    // ----- delete behavior -----

    [Fact]
    public async Task DeletingJob_CascadesToResult_AtTheDatabase()
    {
        var project = await SeedProjectAsync(_db);
        var job = await SeedJobAsync(_db, project.Id);
        _db.AnalysisJobResults.Add(NewResult(job.Id));
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        // Set-based delete: the database's ON DELETE CASCADE must remove the result row.
        (await _db.AnalysisJobs.Where(j => j.Id == job.Id).ExecuteDeleteAsync()).Should().Be(1);

        (await _db.AnalysisJobResults.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task DeletingResult_DoesNotDeleteItsJob()
    {
        var project = await SeedProjectAsync(_db);
        var job = await SeedJobAsync(_db, project.Id);
        _db.AnalysisJobResults.Add(NewResult(job.Id));
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        (await _db.AnalysisJobResults.Where(r => r.JobId == job.Id).ExecuteDeleteAsync()).Should().Be(1);

        (await _db.AnalysisJobs.CountAsync(j => j.Id == job.Id)).Should().Be(1);
    }

    [Fact]
    public async Task DeletingProjectDirectly_WithDependentJob_IsBlockedByRestrict()
    {
        var project = await SeedProjectAsync(_db);
        await SeedJobAsync(_db, project.Id);
        _db.ChangeTracker.Clear();

        // Load the project so its RowVersion matches: the DELETE must be attempted and then
        // rejected by the database FK (RESTRICT), never cascaded silently.
        var tracked = await _db.Projects.SingleAsync(p => p.Id == project.Id);
        _db.Projects.Remove(tracked);

        var act = () => _db.SaveChangesAsync();
        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task DeletingProject_ThroughProjectService_RemovesJobsAndResults()
    {
        var ownerId = Guid.NewGuid();
        var project = await SeedProjectAsync(_db, ownerId);
        var job = await SeedJobAsync(_db, project.Id);
        _db.AnalysisJobResults.Add(NewResult(job.Id));
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        await new ProjectService(_db, new ProjectAccessChecker(_db)).DeleteAsync(ownerId, project.Id);

        _db.ChangeTracker.Clear();
        (await _db.Projects.AnyAsync(p => p.Id == project.Id)).Should().BeFalse();
        (await _db.AnalysisJobs.AnyAsync(j => j.ProjectId == project.Id)).Should().BeFalse();
        (await _db.AnalysisJobResults.AnyAsync(r => r.JobId == job.Id)).Should().BeFalse();
    }

    // ----- concurrency + separation from the legacy analysis graph -----

    [Fact]
    public async Task RowVersion_IsPopulated_AndChangesWhenAnUpdateIsPersisted()
    {
        var project = await SeedProjectAsync(_db);
        var job = await SeedJobAsync(_db, project.Id);
        var initialVersion = Convert.ToHexString(job.RowVersion!);

        // Any persisted update bumps the optimistic concurrency token (plain audit stamp change).
        job.CreatedBy = Guid.NewGuid();
        await _db.SaveChangesAsync();

        Convert.ToHexString(job.RowVersion!).Should().NotBe(initialVersion);
        _db.ChangeTracker.Clear();
        var reloaded = await _db.AnalysisJobs.SingleAsync(j => j.Id == job.Id);
        reloaded.RowVersion.Should().Equal(job.RowVersion!);
    }

    [Fact]
    public async Task AnalysisJobs_CoexistWithLegacyAnalysisRuns_WithoutCoupling()
    {
        // AnalysisJob is independent from AnalysisRun: same project, both graphs persist untouched.
        var owner = Guid.NewGuid();
        var project = await SeedProjectAsync(_db, owner);

        var run = new AnalysisRun
        {
            ProjectId = project.Id,
            EngineName = "HeatV01", EngineVersion = "0.1.0-mvp", ConfigVersion = "mvp-001",
            ConfigSnapshotJson = "{}", InputSnapshotJson = "{}",
            InputHash = new string('b', 64), Status = AnalysisStatus.Succeeded,
        };
        _db.AnalysisRuns.Add(run);
        await _db.SaveChangesAsync();

        _db.AnalysisResults.Add(new AnalysisResult
        {
            AnalysisRunId = run.Id, Metric = "LandSurfaceTempProxy", Unit = "Celsius",
            ValuesJson = "{}", IsEstimated = true,
        });
        await _db.SaveChangesAsync();

        var job = await SeedJobAsync(_db, project.Id);
        _db.AnalysisJobResults.Add(NewResult(job.Id));
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        (await _db.AnalysisRuns.Include(r => r.Result).CountAsync(r => r.ProjectId == project.Id))
            .Should().Be(1);
        (await _db.AnalysisRuns.Include(r => r.Result).SingleAsync(r => r.Id == run.Id))
            .Result.Should().NotBeNull();
        (await _db.AnalysisJobs.CountAsync(j => j.ProjectId == project.Id)).Should().Be(1);
        (await _db.AnalysisJobResults.CountAsync()).Should().Be(1);
    }

    /// <summary>
    /// Test-only save interceptor: commits an identical active job on an independent context
    /// immediately before the losing submission's INSERT. This forces the real filtered unique
    /// index collision deterministically, after the service's initial read has returned null.
    /// </summary>
    private sealed class WinnerBeforeSaveInterceptor : SaveChangesInterceptor
    {
        private readonly string _connectionString;
        private readonly Guid _projectId;
        private readonly Guid _requestedByUserId;
        private readonly string _requestJson;
        private readonly string _requestHash;
        private readonly AnalysisPipelineMode _pipelineMode;
        private readonly bool _clipToBoundary;
        private int _inserted;

        public WinnerBeforeSaveInterceptor(
            string connectionString,
            Guid projectId,
            Guid requestedByUserId,
            string requestJson,
            string requestHash,
            AnalysisPipelineMode pipelineMode,
            bool clipToBoundary)
        {
            _connectionString = connectionString;
            _projectId = projectId;
            _requestedByUserId = requestedByUserId;
            _requestJson = requestJson;
            _requestHash = requestHash;
            _pipelineMode = pipelineMode;
            _clipToBoundary = clipToBoundary;
        }

        public Guid? WinnerId { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.CompareExchange(ref _inserted, 1, 0) == 0)
            {
                var options = new DbContextOptionsBuilder<AppDbContext>()
                    .UseSqlServer(_connectionString,
                        sql => sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
                    .Options;

                await using var winnerDb = new AppDbContext(options);
                var winner = AnalysisJob.Create(
                    _projectId,
                    _requestedByUserId,
                    _requestJson,
                    _requestHash,
                    _pipelineMode,
                    _clipToBoundary);
                winnerDb.AnalysisJobs.Add(winner);
                await winnerDb.SaveChangesAsync(cancellationToken);
                WinnerId = winner.Id;
            }

            return result;
        }
    }

    /// <summary>
    /// Counts the submission service's active-key reads. Two reads prove the loser first found
    /// nothing and then re-queried after the unique collision; the winner injected during
    /// SaveChanges could not have been returned from the initial read.
    /// </summary>
    private sealed class ActiveKeyReadCounter : DbCommandInterceptor
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            CountIfActiveKeyRead(command);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result)
        {
            CountIfActiveKeyRead(command);
            return base.ReaderExecuting(command, eventData, result);
        }

        private void CountIfActiveKeyRead(DbCommand command)
        {
            if (command.CommandText.TrimStart().StartsWith("SELECT", StringComparison.Ordinal)
                && command.CommandText.Contains("FROM [AnalysisJobs]", StringComparison.Ordinal)
                && command.CommandText.Contains("[ActiveIdempotencyKey]", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref _count);
            }
        }
    }

    /// <summary>
    /// Test-only save interceptor that rewrites the pending insert's primary key to a value
    /// already owned by another row, producing a real SQL Server primary-key violation without
    /// any production hook or mocked provider exception.
    /// </summary>
    private sealed class ForceJobIdInterceptor(Guid jobId) : SaveChangesInterceptor
    {
        public bool Rewritten { get; private set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            foreach (var entry in eventData.Context!.ChangeTracker.Entries<AnalysisJob>())
            {
                if (entry.State == EntityState.Added)
                {
                    entry.Entity.Id = jobId;
                    Rewritten = true;
                }
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>
    /// Pauses the defensive repair's set-based update after the service has read a terminal row,
    /// so the test can prove the status predicate refuses to clear a key from a row that became
    /// active again. Registered only by the repair test's context.
    /// </summary>
    private sealed class RepairUpdateGate : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _entered =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _paused;

        public Task Entered => _entered.Task;

        public void Release() => _release.TrySetResult();

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.TrimStart().StartsWith("UPDATE", StringComparison.Ordinal)
                && command.CommandText.Contains("[ActiveIdempotencyKey]", StringComparison.Ordinal)
                && Interlocked.CompareExchange(ref _paused, 1, 0) == 0)
            {
                _entered.TrySetResult();
                await _release.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            }

            return result;
        }
    }
}
