namespace Urbanova.Application.Storage;

/// <summary>
/// Retention seam: decides whether a newly stored artifact expires and when. The default keeps
/// artifacts until an explicit delete. A future policy can derive a lifetime from the artifact
/// kind without changing storage providers or callers.
/// </summary>
public interface IArtifactRetentionPolicy
{
    DateTimeOffset? GetExpiresAt(ArtifactKind kind, DateTimeOffset storedAt);
}

/// <summary>
/// Deletion seam invoked after a provider confirms that an object was removed. Useful for index
/// invalidation, cache eviction or a future retention sweep; failures surface as a storage error
/// because the content is already gone and the inconsistency must not be silent.
/// </summary>
public interface IArtifactDeletionHook
{
    Task OnDeletedAsync(ArtifactReference reference, CancellationToken ct = default);
}

/// <summary>Audit seam. Receives metadata only, never binary content or a physical path.</summary>
public interface IArtifactAuditSink
{
    Task RecordAsync(ArtifactAuditRecord record, CancellationToken ct = default);
}

public sealed class NoExpirationRetentionPolicy : IArtifactRetentionPolicy
{
    public DateTimeOffset? GetExpiresAt(ArtifactKind kind, DateTimeOffset storedAt) => null;
}

public sealed class NoOpArtifactDeletionHook : IArtifactDeletionHook
{
    public Task OnDeletedAsync(ArtifactReference reference, CancellationToken ct = default) =>
        Task.CompletedTask;
}

public sealed class NullArtifactAuditSink : IArtifactAuditSink
{
    public Task RecordAsync(ArtifactAuditRecord record, CancellationToken ct = default) =>
        Task.CompletedTask;
}
