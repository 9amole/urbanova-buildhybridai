using FluentAssertions;
using Urbanova.Domain;
using Urbanova.Domain.Entities;

namespace Urbanova.UnitTests;

/// <summary>
/// PR-2 async analysis persistence foundation: AnalysisJob / AnalysisJobResult entity-boundary
/// invariants. Pure Domain coverage — no DB, no worker, no pipeline semantics.
/// </summary>
public sealed class AnalysisJobDomainTests
{
    private static readonly string ValidHash = new('a', 64);
    private const string MinimalPayload = """{"analysis_year":2026}""";

    private static AnalysisJob NewJob(
        Guid? projectId = null,
        Guid? requestedByUserId = null,
        string requestJson = MinimalPayload,
        string requestHash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
        AnalysisPipelineMode pipelineMode = AnalysisPipelineMode.Proxy,
        bool clipToBoundary = false)
        => AnalysisJob.Create(
            projectId ?? Guid.NewGuid(),
            requestedByUserId ?? Guid.NewGuid(),
            requestJson,
            requestHash,
            pipelineMode,
            clipToBoundary);

    // ----- AnalysisJob -----

    [Fact]
    public void Job_Create_RequiresProjectId()
    {
        var act = () => AnalysisJob.Create(
            Guid.Empty, Guid.NewGuid(), MinimalPayload, ValidHash, AnalysisPipelineMode.Proxy, false);

        act.Should().Throw<ArgumentException>().WithParameterName("projectId");
    }

    [Fact]
    public void Job_Create_RequiresSubmittingUserId()
    {
        var act = () => AnalysisJob.Create(
            Guid.NewGuid(), Guid.Empty, MinimalPayload, ValidHash, AnalysisPipelineMode.Proxy, false);

        act.Should().Throw<ArgumentException>().WithParameterName("requestedByUserId");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Job_Create_RequiresCanonicalRequestJson(string requestJson)
    {
        var act = () => AnalysisJob.Create(
            Guid.NewGuid(), Guid.NewGuid(), requestJson, ValidHash, AnalysisPipelineMode.Proxy, false);

        act.Should().Throw<ArgumentException>().WithParameterName("requestJson");
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("g123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    public void Job_Create_RejectsRequestHashWithInvalidShape(string requestHash)
    {
        var act = () => AnalysisJob.Create(
            Guid.NewGuid(), Guid.NewGuid(), MinimalPayload, requestHash, AnalysisPipelineMode.Proxy, false);

        act.Should().Throw<ArgumentException>().WithParameterName("requestHash");
    }

    [Fact]
    public void Job_Create_RejectsUnknownPipelineMode()
    {
        var act = () => AnalysisJob.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            MinimalPayload,
            ValidHash,
            (AnalysisPipelineMode)42,
            false);

        act.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("pipelineMode");
    }

    [Fact]
    public void Job_Create_StartsQueued_WithTheCanonicalRequestAndActiveKey()
    {
        var projectId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        var job = NewJob(projectId, userId, requestJson: MinimalPayload,
            pipelineMode: AnalysisPipelineMode.Satellite, clipToBoundary: true);

        job.ProjectId.Should().Be(projectId);
        job.RequestedByUserId.Should().Be(userId);
        job.Status.Should().Be(AnalysisStatus.Queued);
        job.RequestJson.Should().Be(MinimalPayload);
        job.RequestHash.Should().Be(ValidHash);
        job.PipelineMode.Should().Be(AnalysisPipelineMode.Satellite);
        job.ClipToBoundary.Should().BeTrue();
        job.ActiveIdempotencyKey.Should().Be(
            AnalysisJob.ComputeActiveIdempotencyKey(userId, projectId, ValidHash));
        job.LeaseOwner.Should().BeNull("a newly created job has never been claimed");
        job.LeaseExpiresAt.Should().BeNull("a newly created job has never been claimed");
        job.AttemptCount.Should().Be(0);
        job.LastAttemptStartedAt.Should().BeNull("a newly created job has never been claimed");
        job.Result.Should().BeNull("a queued job never carries a result");
    }

    [Fact]
    public void ActiveIdempotencyKey_IsScopedByUserProjectAndRequestHash()
    {
        var projectId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var otherUser = Guid.NewGuid();
        var otherProject = Guid.NewGuid();
        var otherHash = new string('b', 64);

        var baseline = AnalysisJob.ComputeActiveIdempotencyKey(userId, projectId, ValidHash);

        baseline.Should().HaveLength(64).And.MatchRegex("^[0-9a-f]{64}$");
        AnalysisJob.ComputeActiveIdempotencyKey(userId, projectId, ValidHash).Should().Be(baseline);
        AnalysisJob.ComputeActiveIdempotencyKey(otherUser, projectId, ValidHash).Should().NotBe(baseline);
        AnalysisJob.ComputeActiveIdempotencyKey(userId, otherProject, ValidHash).Should().NotBe(baseline);
        AnalysisJob.ComputeActiveIdempotencyKey(userId, projectId, otherHash).Should().NotBe(baseline);
    }

    [Fact]
    public void Job_ExposesNoCreationPathIntoATerminalStatus()
    {
        // The factory is the only public creation path; Status is not externally assignable, so
        // no arbitrary initial state can be supplied.
        typeof(AnalysisJob).GetConstructors().Should().BeEmpty();

        typeof(AnalysisJob).GetMethod(nameof(AnalysisJob.Create))!
            .GetParameters().Select(parameter => parameter.ParameterType)
            .Should().Equal(
                typeof(Guid),
                typeof(Guid),
                typeof(string),
                typeof(string),
                typeof(AnalysisPipelineMode),
                typeof(bool));

        typeof(AnalysisJob).GetProperty(nameof(AnalysisJob.Status))!
            .GetSetMethod(nonPublic: false).Should().BeNull("job status is owned by the entity");
        typeof(AnalysisJob).GetProperty(nameof(AnalysisJob.ActiveIdempotencyKey))!
            .GetSetMethod(nonPublic: false).Should().BeNull("the idempotency slot is owned by the entity");

        foreach (var leaseProperty in new[]
                 {
                     nameof(AnalysisJob.LeaseOwner),
                     nameof(AnalysisJob.LeaseExpiresAt),
                     nameof(AnalysisJob.AttemptCount),
                     nameof(AnalysisJob.LastAttemptStartedAt),
                 })
        {
            typeof(AnalysisJob).GetProperty(leaseProperty)!
                .GetSetMethod(nonPublic: false).Should().BeNull(
                    $"{leaseProperty} is worker-coordination state owned by the entity");
        }
    }

    [Fact]
    public void Job_MarkRunning_KeepsTheActiveIdempotencyKey()
    {
        var job = NewJob();
        var key = job.ActiveIdempotencyKey;

        job.MarkRunning();

        job.Status.Should().Be(AnalysisStatus.Running);
        job.ActiveIdempotencyKey.Should().Be(key);
        job.LeaseOwner.Should().BeNull("MarkRunning never fabricates a lease");
        job.LeaseExpiresAt.Should().BeNull("MarkRunning never fabricates a lease");
        job.AttemptCount.Should().Be(0);
    }

    [Fact]
    public void Job_MarkSucceeded_ClearsTheActiveIdempotencyKeyAndLease()
    {
        var job = NewJob();
        var startedAt = DateTimeOffset.UtcNow.AddSeconds(-5);
        SeedLease(job, Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(1), attempts: 3, startedAt);
        job.MarkRunning();

        job.MarkSucceeded();

        job.Status.Should().Be(AnalysisStatus.Succeeded);
        job.ActiveIdempotencyKey.Should().BeNull("the terminal transition releases the idempotency slot");
        job.LeaseOwner.Should().BeNull("the terminal transition abandons the lease");
        job.LeaseExpiresAt.Should().BeNull("the terminal transition abandons the lease");
        job.AttemptCount.Should().Be(3, "attempt history is retained for audit");
        job.LastAttemptStartedAt.Should().Be(startedAt, "attempt history is retained for audit");
    }

    [Fact]
    public void Job_MarkFailed_ClearsTheActiveIdempotencyKeyAndLease()
    {
        var job = NewJob();
        var startedAt = DateTimeOffset.UtcNow.AddSeconds(-5);
        SeedLease(job, Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(1), attempts: 2, startedAt);

        job.MarkFailed();

        job.Status.Should().Be(AnalysisStatus.Failed);
        job.ActiveIdempotencyKey.Should().BeNull("the terminal transition releases the idempotency slot");
        job.LeaseOwner.Should().BeNull("the terminal transition abandons the lease");
        job.LeaseExpiresAt.Should().BeNull("the terminal transition abandons the lease");
        job.AttemptCount.Should().Be(2, "attempt history is retained for audit");
        job.LastAttemptStartedAt.Should().Be(startedAt, "attempt history is retained for audit");
    }

    [Fact]
    public void Job_RejectsTransitionsFromATerminalStatus()
    {
        var succeeded = NewJob();
        succeeded.MarkSucceeded();

        var running = () => succeeded.MarkRunning();
        var succeedAgain = () => succeeded.MarkSucceeded();
        var fail = () => succeeded.MarkFailed();

        running.Should().Throw<InvalidOperationException>();
        succeedAgain.Should().Throw<InvalidOperationException>();
        fail.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Job_EntityBaseFields_FollowCurrentConventions()
    {
        var before = DateTimeOffset.UtcNow;

        var job = NewJob();

        job.Id.Should().NotBe(Guid.Empty);
        job.CreatedAt.Should().BeOnOrAfter(before)
            .And.BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        job.UpdatedAt.Should().BeCloseTo(job.CreatedAt, TimeSpan.FromMilliseconds(1));
        job.CreatedBy.Should().BeNull("system-created rows carry no creator");
        job.RowVersion.Should().BeNull("the rowversion token is assigned by SQL Server");
    }

    /// <summary>
    /// Test-only lease seeding: lease state is written by atomic SQL in production, never by a
    /// public entity method, so the terminal-clearing tests set the private state directly.
    /// </summary>
    private static void SeedLease(
        AnalysisJob job,
        Guid owner,
        DateTimeOffset expiresAt,
        int attempts,
        DateTimeOffset startedAt)
    {
        typeof(AnalysisJob).GetProperty(nameof(AnalysisJob.LeaseOwner))!.SetValue(job, owner);
        typeof(AnalysisJob).GetProperty(nameof(AnalysisJob.LeaseExpiresAt))!.SetValue(job, expiresAt);
        typeof(AnalysisJob).GetProperty(nameof(AnalysisJob.AttemptCount))!.SetValue(job, attempts);
        typeof(AnalysisJob).GetProperty(nameof(AnalysisJob.LastAttemptStartedAt))!.SetValue(job, startedAt);
    }

    // ----- AnalysisJobResult -----

    [Fact]
    public void Result_Create_RequiresJobId()
    {
        var act = () => AnalysisJobResult.Create(Guid.Empty, MinimalPayload, ValidHash, 10);

        act.Should().Throw<ArgumentException>().WithParameterName("jobId");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Result_Create_RequiresPayloadJson(string payloadJson)
    {
        var act = () => AnalysisJobResult.Create(Guid.NewGuid(), payloadJson, ValidHash, 10);

        act.Should().Throw<ArgumentException>().WithParameterName("payloadJson");
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcde")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdeff")]
    public void Result_Create_RejectsHashWithInvalidLength(string payloadHash)
    {
        var act = () => AnalysisJobResult.Create(Guid.NewGuid(), MinimalPayload, payloadHash, 10);

        act.Should().Throw<ArgumentException>().WithParameterName("payloadHash");
    }

    [Theory]
    [InlineData("g123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData(" 123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcde-")]
    public void Result_Create_RejectsNonHexHash(string payloadHash)
    {
        var act = () => AnalysisJobResult.Create(Guid.NewGuid(), MinimalPayload, payloadHash, 10);

        act.Should().Throw<ArgumentException>().WithParameterName("payloadHash");
    }

    [Fact]
    public void Result_Create_RejectsNegativeSizeBytes()
    {
        var act = () => AnalysisJobResult.Create(Guid.NewGuid(), MinimalPayload, ValidHash, -1);

        act.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("sizeBytes");
    }

    [Fact]
    public void Result_Create_ValidInput_ConstructsRowWithUtcCreatedAt()
    {
        var jobId = Guid.NewGuid();
        var before = DateTimeOffset.UtcNow;

        var result = AnalysisJobResult.Create(jobId, MinimalPayload, ValidHash, 1234);

        result.JobId.Should().Be(jobId);
        result.PayloadJson.Should().Be(MinimalPayload);
        result.PayloadHash.Should().Be(ValidHash);
        result.SizeBytes.Should().Be(1234);
        result.CreatedAt.Should().BeOnOrAfter(before)
            .And.BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        result.CreatedAt.Offset.Should().Be(TimeSpan.Zero, "timestamps follow the UTC convention");
        result.Job.Should().BeNull("navigation is wired by EF only");
    }

    [Fact]
    public void Result_Create_TreatsPayloadAsOpaqueText()
    {
        // Non-JSON text passes through verbatim: the Domain never parses or interprets payloads.
        const string opaque = "raw pipeline bytes { not json";

        var result = AnalysisJobResult.Create(Guid.NewGuid(), opaque, ValidHash, opaque.Length);

        result.PayloadJson.Should().Be(opaque);
    }

    [Fact]
    public void Result_IsNotExternallyMutableAfterCreation()
    {
        typeof(AnalysisJobResult).GetConstructors().Should().BeEmpty();
        typeof(AnalysisJobResult).GetProperties()
            .Should().OnlyContain(p => p.GetSetMethod(nonPublic: false) == null,
                "result fields are immutability-enforced at the entity boundary");
    }
}
