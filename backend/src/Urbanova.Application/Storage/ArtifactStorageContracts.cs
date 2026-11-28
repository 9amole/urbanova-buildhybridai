namespace Urbanova.Application.Storage;

/// <summary>
/// Binary-content port. Implementations own bytes only; metadata, authorization and retention
/// decisions stay in .NET. Call providers through <see cref="IArtifactStorage"/> so size limits,
/// content-type policy and lifecycle hooks are always applied.
/// </summary>
public interface IObjectStorageProvider
{
    /// <summary>
    /// Writes the object. Implementations must consume <paramref name="content"/> to the end and
    /// return the number of bytes actually written; the facade rejects a partial consumption or a
    /// receipt whose size does not match the bytes it observed.
    /// <para>
    /// Atomicity contract: a throwing <see cref="PutAsync"/> must not leave a completed object
    /// visible at the requested key. The provider owns cleanup for every failure that occurs
    /// before it returns a successful receipt. Facade compensation applies only after a successful
    /// receipt (including a receipt for a different key) or a detected post-write validation or
    /// hook failure.
    /// </para>
    /// </summary>
    Task<StoredObject> PutAsync(
        ArtifactObjectKey key,
        Stream content,
        string contentType,
        CancellationToken ct = default);

    Task<Stream> OpenReadAsync(ArtifactObjectKey key, CancellationToken ct = default);

    Task<bool> ExistsAsync(ArtifactObjectKey key, CancellationToken ct = default);

    /// <returns><c>true</c> when an object existed and was removed; <c>false</c> when already absent.</returns>
    Task<bool> DeleteAsync(ArtifactObjectKey key, CancellationToken ct = default);
}

/// <summary>Write receipt: the key plus the bytes actually measured by the provider.</summary>
public sealed record StoredObject(ArtifactObjectKey Key, long SizeBytes);

public sealed record ArtifactWriteRequest(
    ArtifactObjectKey Key,
    string FileName,
    string ContentType,
    long? DeclaredLengthBytes,
    Stream Content,
    Guid? CreatedBy = null);

public sealed record ArtifactDeleteRequest(ArtifactObjectKey Key, Guid? ActorId = null);

/// <summary>
/// Application-facing artifact port. It enforces the shared content policy and size limit and
/// invokes retention, deletion and audit hooks around the selected provider.
/// <para>
/// Authorization is intentionally not decided here: the caller must verify that the acting user
/// may access the tenant/project in the key before invoking this port. The key itself is always
/// tenant/project-scoped, so a future authorization layer cannot lose that context.
/// </para>
/// </summary>
public interface IArtifactStorage
{
    Task<ArtifactMetadata> PutAsync(ArtifactWriteRequest request, CancellationToken ct = default);

    Task<Stream> OpenReadAsync(ArtifactObjectKey key, CancellationToken ct = default);

    Task<bool> ExistsAsync(ArtifactObjectKey key, CancellationToken ct = default);

    /// <returns><c>true</c> when an object existed and was removed; <c>false</c> when already absent.</returns>
    Task<bool> DeleteAsync(ArtifactDeleteRequest request, CancellationToken ct = default);
}
