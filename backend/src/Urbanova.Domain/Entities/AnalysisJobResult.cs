namespace Urbanova.Domain.Entities;

/// <summary>
/// Persisted raw pipeline result payload for an <see cref="AnalysisJob"/> (1:0..1, JobId is
/// both PK and FK). Immutable after creation: <see cref="PayloadJson"/> is opaque text — the
/// Domain never parses, normalizes or validates the scientific response. No parsed sections,
/// no zone geometry, no reference to <see cref="AnalysisResult"/>.
/// </summary>
public sealed class AnalysisJobResult
{
    /// <summary>Primary key and FK to <see cref="AnalysisJob"/>. Result is never created without a job.</summary>
    public Guid JobId { get; private set; }

    public AnalysisJob? Job { get; private set; }

    /// <summary>Opaque pipeline response payload, stored verbatim (nvarchar(max)).</summary>
    public string PayloadJson { get; private set; } = string.Empty;

    /// <summary>SHA-256 hex digest of the payload: exactly 64 hexadecimal characters.</summary>
    public string PayloadHash { get; private set; } = string.Empty;

    public long SizeBytes { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    private AnalysisJobResult()
    {
    }

    /// <summary>Intended creation path; validates the persistence-boundary invariants.</summary>
    public static AnalysisJobResult Create(Guid jobId, string payloadJson, string payloadHash, long sizeBytes)
    {
        if (jobId == Guid.Empty)
            throw new ArgumentException("Analysis job result requires a job id.", nameof(jobId));
        if (string.IsNullOrWhiteSpace(payloadJson))
            throw new ArgumentException("Pipeline result payload is required.", nameof(payloadJson));
        if (!IsSha256Hex(payloadHash))
            throw new ArgumentException("Payload hash must be exactly 64 hexadecimal characters.", nameof(payloadHash));
        if (sizeBytes < 0)
            throw new ArgumentOutOfRangeException(nameof(sizeBytes), "Payload size must not be negative.");

        return new AnalysisJobResult
        {
            JobId = jobId,
            PayloadJson = payloadJson,
            PayloadHash = payloadHash,
            SizeBytes = sizeBytes,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private static bool IsSha256Hex(string? hash)
        => hash is { Length: 64 } && hash.All(char.IsAsciiHexDigit);
}
