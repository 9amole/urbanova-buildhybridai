using Microsoft.Extensions.Options;

namespace Urbanova.Application.Storage;

/// <summary>
/// Provider-neutral artifact storage facade. It is the only component that applies the shared
/// content-type policy and measured size limit, computes the SHA-256 content hash and invokes the
/// retention, deletion and audit seams around the selected object-storage provider.
/// </summary>
public sealed class ArtifactStorage : IArtifactStorage
{
    private readonly IObjectStorageProvider _provider;
    private readonly ArtifactStorageOptions _options;
    private readonly IArtifactRetentionPolicy _retentionPolicy;
    private readonly IArtifactDeletionHook _deletionHook;
    private readonly IArtifactAuditSink _auditSink;

    public ArtifactStorage(
        IObjectStorageProvider provider,
        IOptions<ArtifactStorageOptions> options,
        IArtifactRetentionPolicy retentionPolicy,
        IArtifactDeletionHook deletionHook,
        IArtifactAuditSink auditSink)
    {
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value;
        _retentionPolicy = retentionPolicy ?? throw new ArgumentNullException(nameof(retentionPolicy));
        _deletionHook = deletionHook ?? throw new ArgumentNullException(nameof(deletionHook));
        _auditSink = auditSink ?? throw new ArgumentNullException(nameof(auditSink));
    }

    public async Task<ArtifactMetadata> PutAsync(
        ArtifactWriteRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var key = request.Key ?? throw ArtifactStorageException.InvalidRequest("A key is required.");
        var fileName = NormalizeFileName(request.FileName);
        if (request.Content is null)
            throw ArtifactStorageException.InvalidRequest("Content is required.");

        if (!ArtifactContentTypes.TryNormalize(request.ContentType, out var contentType))
            throw ArtifactStorageException.InvalidContentType();
        if (!ArtifactContentTypes.IsAllowed(contentType, _options.AllowedContentTypes))
            throw ArtifactStorageException.ContentTypeNotAllowed(contentType);

        if (request.DeclaredLengthBytes is < 0)
            throw ArtifactStorageException.InvalidRequest("DeclaredLengthBytes must not be negative.");
        if (request.DeclaredLengthBytes > _options.MaxObjectBytes)
            throw ArtifactStorageException.TooLarge(_options.MaxObjectBytes);

        var storedAt = DateTimeOffset.UtcNow;
        var expiresAt = _retentionPolicy.GetExpiresAt(key.Kind, storedAt);
        if (expiresAt is { } expiry && expiry <= storedAt)
            throw ArtifactStorageException.InvalidRequest("Retention expiry must be after the storage time.");

        using var content = new SizeLimitedHashingStream(request.Content, _options.MaxObjectBytes);

        StoredObject stored;
        try
        {
            stored = await _provider.PutAsync(key, content, contentType, ct);
        }
        catch (ArtifactStorageException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw ArtifactStorageException.StorageFailure(
                "The storage provider failed to write the artifact.", ex);
        }

        if (!stored.Key.Equals(key))
        {
            // The receipt is authoritative about where the provider wrote the bytes, so
            // compensate that key. The requested key is intentionally left alone: the provider
            // reported writing elsewhere, and the requested key may still hold a previous valid
            // artifact that this failed write did not replace.
            await TryDeleteAsync(stored.Key);
            throw ArtifactStorageException.StorageFailure(
                "The storage provider returned a receipt for a different object.");
        }

        if (!content.IsComplete)
        {
            await TryDeleteAsync(key);
            throw ArtifactStorageException.StorageFailure(
                "The storage provider did not consume the artifact content to the end.");
        }

        if (stored.SizeBytes <= 0)
        {
            await TryDeleteAsync(key);
            throw ArtifactStorageException.InvalidContent();
        }

        if (stored.SizeBytes != content.BytesRead)
        {
            await TryDeleteAsync(key);
            throw ArtifactStorageException.StorageFailure(
                "The storage provider reported a size that does not match the content written.");
        }

        var reference = new ArtifactReference(key);
        var metadata = new ArtifactMetadata(
            reference,
            fileName,
            contentType,
            stored.SizeBytes,
            content.Sha256Hex,
            request.CreatedBy,
            storedAt,
            expiresAt);

        try
        {
            await _auditSink.RecordAsync(
                new ArtifactAuditRecord(
                    ArtifactAuditAction.Stored,
                    reference,
                    request.CreatedBy,
                    storedAt,
                    metadata),
                ct);
        }
        catch (OperationCanceledException)
        {
            await TryDeleteAsync(key);
            throw;
        }
        catch (Exception ex)
        {
            await TryDeleteAsync(key);
            throw ArtifactStorageException.StorageFailure(
                "The artifact audit hook failed after storage; the written object was removed.", ex);
        }

        return metadata;
    }

    public async Task<Stream> OpenReadAsync(
        ArtifactObjectKey key,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(key);

        try
        {
            return await _provider.OpenReadAsync(key, ct);
        }
        catch (ArtifactStorageException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw ArtifactStorageException.StorageFailure(
                "The storage provider failed to read the artifact.", ex);
        }
    }

    public async Task<bool> ExistsAsync(
        ArtifactObjectKey key,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(key);

        try
        {
            return await _provider.ExistsAsync(key, ct);
        }
        catch (ArtifactStorageException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw ArtifactStorageException.StorageFailure(
                "The storage provider failed to check the artifact.", ex);
        }
    }

    public async Task<bool> DeleteAsync(
        ArtifactDeleteRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var key = request.Key ?? throw ArtifactStorageException.InvalidRequest("A key is required.");

        bool deleted;
        try
        {
            deleted = await _provider.DeleteAsync(key, ct);
        }
        catch (ArtifactStorageException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw ArtifactStorageException.StorageFailure(
                "The storage provider failed to delete the artifact.", ex);
        }

        if (!deleted)
            return false;

        var reference = new ArtifactReference(key);
        try
        {
            await _deletionHook.OnDeletedAsync(reference, ct);
            await _auditSink.RecordAsync(
                new ArtifactAuditRecord(
                    ArtifactAuditAction.Deleted,
                    reference,
                    request.ActorId,
                    DateTimeOffset.UtcNow),
                ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw ArtifactStorageException.StorageFailure(
                "The artifact was deleted but a lifecycle hook failed.", ex);
        }

        return true;
    }

    private async Task TryDeleteAsync(ArtifactObjectKey key)
    {
        try
        {
            await _provider.DeleteAsync(key, CancellationToken.None);
        }
        catch
        {
            // Best effort only: the original failure is the one the caller must observe.
        }
    }

    private static string NormalizeFileName(string? fileName)
    {
        var value = fileName?.Trim();
        if (string.IsNullOrEmpty(value))
            throw ArtifactStorageException.InvalidRequest("A display file name is required.");
        if (value.Length > 255)
            throw ArtifactStorageException.InvalidRequest("The display file name is too long.");
        if (value is "." or "..")
            throw ArtifactStorageException.InvalidRequest("The display file name is not valid.");
        if (value.IndexOfAny(['/', '\\']) >= 0)
            throw ArtifactStorageException.InvalidRequest("The display file name must not contain a path.");
        if (value.Any(char.IsControl))
            throw ArtifactStorageException.InvalidRequest("The display file name contains control characters.");

        return value;
    }
}
