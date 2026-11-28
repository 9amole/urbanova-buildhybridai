using Microsoft.Extensions.Options;
using Urbanova.Application.Storage;

namespace Urbanova.Infrastructure.Storage;

/// <summary>
/// Filesystem-backed binary object store. Layout mirrors the validated object key:
/// <c>{root}/tenants/{tenantId}/projects/{projectId}/{kind}/{artifactId}{extension}</c>.
/// <para>
/// Writes go to a temporary sibling file and are promoted with an overwrite move, so a failed or
/// cancelled write never leaves a partial artifact under the final key. The provider stores
/// bytes only; content type and all other metadata remain in .NET.
/// </para>
/// </summary>
public sealed class LocalFileSystemObjectStorageProvider : IObjectStorageProvider
{
    private const int BufferSize = 81920;

    private readonly ArtifactStorageOptions _options;

    public LocalFileSystemObjectStorageProvider(IOptions<ArtifactStorageOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value;
    }

    private string Root => Path.IsPathRooted(_options.LocalRootPath)
        ? Path.GetFullPath(_options.LocalRootPath)
        : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, _options.LocalRootPath));

    public async Task<StoredObject> PutAsync(
        ArtifactObjectKey key,
        Stream content,
        string contentType,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(content);
        if (!ArtifactContentTypes.TryNormalize(contentType, out _))
            throw ArtifactStorageException.InvalidContentType();

        var fullPath = Resolve(key);
        var directory = Path.GetDirectoryName(fullPath)
            ?? throw ArtifactStorageException.StorageFailure("The target directory could not be resolved.");
        var temporaryPath = Path.Combine(
            directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            Directory.CreateDirectory(directory);

            await using (var destination = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                BufferSize,
                FileOptions.Asynchronous))
            {
                await content.CopyToAsync(destination, ct);
                await destination.FlushAsync(ct);
            }

            File.Move(temporaryPath, fullPath, overwrite: true);
            return new StoredObject(key, new FileInfo(fullPath).Length);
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
                "The artifact could not be written to local storage.", ex);
        }
        finally
        {
            TryDeleteFile(temporaryPath);
        }
    }

    public Task<Stream> OpenReadAsync(ArtifactObjectKey key, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        var fullPath = Resolve(key);

        try
        {
            Stream stream = new FileStream(
                fullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                BufferSize,
                FileOptions.Asynchronous);
            return Task.FromResult(stream);
        }
        catch (FileNotFoundException)
        {
            throw ArtifactStorageException.NotFound(key);
        }
        catch (DirectoryNotFoundException)
        {
            throw ArtifactStorageException.NotFound(key);
        }
        catch (ArtifactStorageException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw ArtifactStorageException.StorageFailure(
                "The artifact could not be opened from local storage.", ex);
        }
    }

    public Task<bool> ExistsAsync(ArtifactObjectKey key, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        var fullPath = Resolve(key);

        try
        {
            return Task.FromResult(File.Exists(fullPath));
        }
        catch (Exception ex)
        {
            throw ArtifactStorageException.StorageFailure(
                "The artifact could not be checked in local storage.", ex);
        }
    }

    public Task<bool> DeleteAsync(ArtifactObjectKey key, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        var fullPath = Resolve(key);

        try
        {
            if (!File.Exists(fullPath))
                return Task.FromResult(false);

            File.Delete(fullPath);
            return Task.FromResult(true);
        }
        catch (DirectoryNotFoundException)
        {
            return Task.FromResult(false);
        }
        catch (ArtifactStorageException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw ArtifactStorageException.StorageFailure(
                "The artifact could not be deleted from local storage.", ex);
        }
    }

    /// <summary>
    /// Resolves a validated key under the configured root. The prefix check uses a
    /// separator-suffixed root so sibling directories cannot pass (<c>root</c> vs <c>root_evil</c>).
    /// </summary>
    private string Resolve(ArtifactObjectKey key)
    {
        var root = Root;
        var comparisonRoot = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;
        var relative = key.Value.Replace('/', Path.DirectorySeparatorChar);
        var fullPath = Path.GetFullPath(Path.Combine(root, relative));

        if (!fullPath.StartsWith(comparisonRoot, StringComparison.OrdinalIgnoreCase))
            throw ArtifactStorageException.InvalidObjectKey("The artifact path escapes the storage root.");

        return fullPath;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Best effort cleanup of a temporary file; the original failure is preserved.
        }
    }
}
