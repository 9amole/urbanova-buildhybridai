using Microsoft.Extensions.Options;
using Urbanova.Application.Storage;

namespace Urbanova.Infrastructure.Storage;

/// <summary>
/// S3-compatible object-storage adapter scaffolding. The port, configuration section, provider
/// switch, bucket/region/endpoint shape and key layout are defined; the SDK-backed implementation
/// (credential chain, multipart upload, retries, server-side encryption and integration tests) is
/// deliberately not part of B5.
/// <para>
/// Every operation fails closed with <see cref="ArtifactStorageErrorCodes.StorageUnavailable"/>,
/// and the options validator refuses <c>Provider=S3</c> at startup. A deployment therefore cannot
/// silently believe it is writing to object storage when no adapter exists.
/// </para>
/// </summary>
public sealed class S3CompatibleObjectStorageProvider : IObjectStorageProvider
{
    private readonly S3CompatibleStorageOptions _options;

    public S3CompatibleObjectStorageProvider(IOptions<ArtifactStorageOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value.S3;
    }

    /// <summary>Exposed for a future adapter and for configuration-shape tests; never a credential.</summary>
    public string BucketName => _options.BucketName;

    public Task<StoredObject> PutAsync(
        ArtifactObjectKey key,
        Stream content,
        string contentType,
        CancellationToken ct = default) =>
        Task.FromException<StoredObject>(Unavailable());

    public Task<Stream> OpenReadAsync(ArtifactObjectKey key, CancellationToken ct = default) =>
        Task.FromException<Stream>(Unavailable());

    public Task<bool> ExistsAsync(ArtifactObjectKey key, CancellationToken ct = default) =>
        Task.FromException<bool>(Unavailable());

    public Task<bool> DeleteAsync(ArtifactObjectKey key, CancellationToken ct = default) =>
        Task.FromException<bool>(Unavailable());

    private static ArtifactStorageException Unavailable() =>
        ArtifactStorageException.StorageUnavailable(
            "the S3-compatible adapter is scaffolding only in B5 and cannot be selected until its implementation lands.");
}
