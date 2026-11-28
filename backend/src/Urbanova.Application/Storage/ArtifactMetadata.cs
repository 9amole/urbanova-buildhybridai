namespace Urbanova.Application.Storage;

/// <summary>
/// Durable pointer to one binary artifact. Services that need to remember an output (analysis
/// results, reports, AI artifacts) persist this reference instead of a provider-specific path.
/// </summary>
public sealed record ArtifactReference
{
    public ArtifactReference(ArtifactObjectKey key)
    {
        Key = key ?? throw new ArgumentNullException(nameof(key));
    }

    public ArtifactObjectKey Key { get; }

    public Guid ArtifactId => Key.ArtifactId;

    public Guid TenantId => Key.TenantId;

    public Guid ProjectId => Key.ProjectId;

    public ArtifactKind Kind => Key.Kind;
}

/// <summary>
/// Metadata owned by .NET. It describes the binary content but never contains it, so it is safe
/// to persist in SQL in a future migration (no BLOB/byte[] column belongs here).
/// </summary>
public sealed record ArtifactMetadata(
    ArtifactReference Reference,
    string FileName,
    string ContentType,
    long SizeBytes,
    string Sha256Hex,
    Guid? CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt)
{
    public Guid ArtifactId => Reference.ArtifactId;

    public Guid TenantId => Reference.TenantId;

    public Guid ProjectId => Reference.ProjectId;

    public ArtifactKind Kind => Reference.Kind;

    public ArtifactObjectKey ObjectKey => Reference.Key;
}

public enum ArtifactAuditAction
{
    Stored = 1,
    Deleted = 2,
}

/// <summary>
/// Metadata-only audit event. No content, physical path or provider credential is included.
/// </summary>
public sealed record ArtifactAuditRecord(
    ArtifactAuditAction Action,
    ArtifactReference Reference,
    Guid? ActorId,
    DateTimeOffset OccurredAt,
    ArtifactMetadata? Metadata = null);
