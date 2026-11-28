using System.Security.Cryptography;
using System.Text;
using Urbanova.Domain.Common;

namespace Urbanova.Domain.Entities;

/// <summary>
/// Persisted asynchronous AI/Data pipeline analysis job. Deliberately separate from the
/// synchronous HeatV01 <see cref="AnalysisRun"/>: ownership is the Project boundary, while the
/// submitting user and the exact canonical execution request are captured for durable queueing
/// and idempotent replay.
/// <para>
/// Construct via <see cref="Create"/> so every new job starts <see cref="AnalysisStatus.Queued"/>
/// with a non-null <see cref="ActiveIdempotencyKey"/>. The key is unique while the job is active
/// (queued/running) and becomes null on every terminal transition, which releases the idempotency
/// slot and lets the database enforce "one active job per user + project + request hash" without
/// any process-local lock.
/// </para>
/// <para>
/// Worker coordination is persisted here so multiple processes can share the queue safely:
/// <see cref="LeaseOwner"/> identifies the current attempt, <see cref="LeaseExpiresAt"/> bounds
/// it, <see cref="AttemptCount"/> fences stale owners, and <see cref="LastAttemptStartedAt"/>
/// records when the current attempt was claimed. Claim, renewal and release are atomic
/// set-based database operations; terminal transitions clear the lease and the idempotency slot
/// together. No executor, result parsing, credential or output-path state exists here.
/// </para>
/// </summary>
public sealed class AnalysisJob : EntityBase
{
    /// <summary>Public idempotency version prefix for the derived active key.</summary>
    private const string ActiveKeyDomain = "urbanova.analysis-job.idempotency.v1";

    public Guid ProjectId { get; private set; }

    public Project? Project { get; private set; }

    /// <summary>
    /// Authenticated user who submitted the job. Part of the idempotency scope; never derived
    /// from the project owner so a future ownership change cannot merge two callers' requests.
    /// </summary>
    public Guid RequestedByUserId { get; private set; }

    public AnalysisStatus Status { get; private set; } = AnalysisStatus.Queued;

    /// <summary>
    /// Canonical Python <c>AnalysisRequestSchema</c> JSON captured at submission time. Stored as
    /// opaque text; the Domain never parses or rewrites it.
    /// </summary>
    public string RequestJson { get; private set; } = string.Empty;

    /// <summary>Lowercase SHA-256 hex digest of the canonical request + execution context.</summary>
    public string RequestHash { get; private set; } = string.Empty;

    /// <summary>Execution mode captured for the queued job.</summary>
    public AnalysisPipelineMode PipelineMode { get; private set; }

    /// <summary>Validated public clip flag captured for the queued job.</summary>
    public bool ClipToBoundary { get; private set; }

    /// <summary>
    /// Database-enforced idempotency slot: SHA-256 hex of user + project + request hash while the
    /// job is queued/running, and null after the terminal transition. A filtered unique index
    /// makes concurrent duplicate submissions collide in SQL Server instead of creating two
    /// active jobs.
    /// </summary>
    public string? ActiveIdempotencyKey { get; private set; }

    /// <summary>
    /// Random per-process owner id of the worker currently holding the lease. Null when the job
    /// has never been claimed or its lease was released/cleared.
    /// </summary>
    public Guid? LeaseOwner { get; private set; }

    /// <summary>
    /// Database UTC instant after which the current lease is stale and the job becomes claimable
    /// again. Null when no lease is held.
    /// </summary>
    public DateTimeOffset? LeaseExpiresAt { get; private set; }

    /// <summary>
    /// Number of claim attempts recorded for this job. Incremented atomically by every claim and
    /// used to fence renewal/release from a superseded worker.
    /// </summary>
    public int AttemptCount { get; private set; }

    /// <summary>
    /// Database UTC instant at which the current attempt was claimed. Historical only; terminal
    /// transitions keep it for audit.
    /// </summary>
    public DateTimeOffset? LastAttemptStartedAt { get; private set; }

    public AnalysisJobResult? Result { get; private set; }

    private AnalysisJob()
    {
    }

    /// <summary>
    /// Intended creation path: a job always starts Queued for a real project, a real submitting
    /// user and a complete canonical request.
    /// </summary>
    public static AnalysisJob Create(
        Guid projectId,
        Guid requestedByUserId,
        string requestJson,
        string requestHash,
        AnalysisPipelineMode pipelineMode,
        bool clipToBoundary)
    {
        if (projectId == Guid.Empty)
            throw new ArgumentException("Analysis job requires a project id.", nameof(projectId));
        if (requestedByUserId == Guid.Empty)
            throw new ArgumentException("Analysis job requires the submitting user id.", nameof(requestedByUserId));
        if (string.IsNullOrWhiteSpace(requestJson))
            throw new ArgumentException("Analysis job requires a canonical request payload.", nameof(requestJson));
        if (!IsLowercaseSha256Hex(requestHash))
            throw new ArgumentException(
                "Request hash must be exactly 64 lowercase hexadecimal characters.",
                nameof(requestHash));
        if (!Enum.IsDefined(pipelineMode))
            throw new ArgumentOutOfRangeException(nameof(pipelineMode), "Pipeline mode must be a defined value.");

        return new AnalysisJob
        {
            ProjectId = projectId,
            RequestedByUserId = requestedByUserId,
            Status = AnalysisStatus.Queued,
            RequestJson = requestJson,
            RequestHash = requestHash,
            PipelineMode = pipelineMode,
            ClipToBoundary = clipToBoundary,
            ActiveIdempotencyKey = ComputeActiveIdempotencyKey(requestedByUserId, projectId, requestHash),
        };
    }

    /// <summary>
    /// Derives the persisted active-job key. The fixed version prefix and newline-separated
    /// fixed-width components make the input unambiguous (no concatenation collisions).
    /// </summary>
    public static string ComputeActiveIdempotencyKey(
        Guid requestedByUserId,
        Guid projectId,
        string requestHash)
    {
        if (requestedByUserId == Guid.Empty)
            throw new ArgumentException("An idempotency key requires the submitting user id.", nameof(requestedByUserId));
        if (projectId == Guid.Empty)
            throw new ArgumentException("An idempotency key requires a project id.", nameof(projectId));
        if (!IsLowercaseSha256Hex(requestHash))
            throw new ArgumentException(
                "An idempotency key requires a 64-character lowercase SHA-256 request hash.",
                nameof(requestHash));

        var material = $"{ActiveKeyDomain}\n{requestedByUserId:D}\n{projectId:D}\n{requestHash}";

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(material)));
    }

    /// <summary>Queued → Running. The active idempotency slot stays held while running.</summary>
    public void MarkRunning()
    {
        if (Status != AnalysisStatus.Queued)
            throw new InvalidOperationException("Only a queued analysis job can start running.");

        Status = AnalysisStatus.Running;
    }

    /// <summary>
    /// Running/queued → Succeeded. Clears the active idempotency key and every lease field in the
    /// same tracked update, so the terminal state, the released slot and the abandoned lease
    /// commit atomically.
    /// </summary>
    public void MarkSucceeded()
    {
        if (Status is not (AnalysisStatus.Queued or AnalysisStatus.Running))
            throw new InvalidOperationException("Only an active analysis job can succeed.");

        Status = AnalysisStatus.Succeeded;
        ActiveIdempotencyKey = null;
        ClearLease();
    }

    /// <summary>
    /// Queued/running → Failed. Clears the active idempotency key and every lease field in the
    /// same tracked update, so the terminal state, the released slot and the abandoned lease
    /// commit atomically.
    /// </summary>
    public void MarkFailed()
    {
        if (Status is not (AnalysisStatus.Queued or AnalysisStatus.Running))
            throw new InvalidOperationException("Only an active analysis job can fail.");

        Status = AnalysisStatus.Failed;
        ActiveIdempotencyKey = null;
        ClearLease();
    }

    private void ClearLease()
    {
        LeaseOwner = null;
        LeaseExpiresAt = null;
    }

    private static bool IsLowercaseSha256Hex(string? hash)
        => hash is { Length: 64 } && hash.All(character =>
            character is >= '0' and <= '9' or >= 'a' and <= 'f');
}
