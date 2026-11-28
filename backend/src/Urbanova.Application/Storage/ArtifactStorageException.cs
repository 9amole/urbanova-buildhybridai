namespace Urbanova.Application.Storage;

/// <summary>
/// Stable error codes for the artifact storage foundation. The API/worker layers will map these
/// to their own transport codes; storage never exposes physical paths or provider internals.
/// </summary>
public static class ArtifactStorageErrorCodes
{
    public const string InvalidScope = "ARTIFACT_INVALID_SCOPE";
    public const string InvalidObjectKey = "ARTIFACT_INVALID_KEY";
    public const string InvalidRequest = "ARTIFACT_INVALID_REQUEST";
    public const string InvalidContent = "ARTIFACT_INVALID_CONTENT";
    public const string InvalidContentType = "ARTIFACT_CONTENT_TYPE_INVALID";
    public const string ContentTypeNotAllowed = "ARTIFACT_CONTENT_TYPE_NOT_ALLOWED";
    public const string TooLarge = "ARTIFACT_TOO_LARGE";
    public const string NotFound = "ARTIFACT_NOT_FOUND";
    public const string StorageFailure = "ARTIFACT_STORAGE_FAILURE";
    public const string StorageUnavailable = "ARTIFACT_STORAGE_UNAVAILABLE";
}

/// <summary>
/// Artifact storage failures. Messages are safe for callers: they never include a physical path,
/// a provider credential or binary content.
/// </summary>
public sealed class ArtifactStorageException : Exception
{
    public ArtifactStorageException(string errorCode, string message)
        : base(message)
    {
        ErrorCode = errorCode;
    }

    public ArtifactStorageException(string errorCode, string message, Exception inner)
        : base(message, inner)
    {
        ErrorCode = errorCode;
    }

    public string ErrorCode { get; }

    public static ArtifactStorageException InvalidScope(string detail) =>
        new(ArtifactStorageErrorCodes.InvalidScope, $"Artifact scope is invalid: {detail}");

    public static ArtifactStorageException InvalidObjectKey(string detail) =>
        new(ArtifactStorageErrorCodes.InvalidObjectKey, $"Artifact object key is invalid: {detail}");

    public static ArtifactStorageException InvalidRequest(string detail) =>
        new(ArtifactStorageErrorCodes.InvalidRequest, $"Artifact request is invalid: {detail}");

    public static ArtifactStorageException InvalidContent() =>
        new(ArtifactStorageErrorCodes.InvalidContent, "Artifact content is empty.");

    public static ArtifactStorageException InvalidContentType() =>
        new(ArtifactStorageErrorCodes.InvalidContentType, "A valid artifact content type is required.");

    public static ArtifactStorageException ContentTypeNotAllowed(string contentType) =>
        new(ArtifactStorageErrorCodes.ContentTypeNotAllowed,
            $"Artifact content type '{contentType}' is not allowed by the storage policy.");

    public static ArtifactStorageException TooLarge(long maxBytes) =>
        new(ArtifactStorageErrorCodes.TooLarge,
            $"Artifact exceeds the configured storage limit of {maxBytes} bytes.");

    public static ArtifactStorageException NotFound(ArtifactObjectKey key) =>
        new(ArtifactStorageErrorCodes.NotFound, $"Artifact '{key.Value}' was not found.");

    public static ArtifactStorageException StorageFailure(string detail, Exception? inner = null) =>
        inner is null
            ? new(ArtifactStorageErrorCodes.StorageFailure, $"Artifact storage failure: {detail}")
            : new(ArtifactStorageErrorCodes.StorageFailure, $"Artifact storage failure: {detail}", inner);

    public static ArtifactStorageException StorageUnavailable(string detail) =>
        new(ArtifactStorageErrorCodes.StorageUnavailable, $"Artifact storage is unavailable: {detail}");
}
