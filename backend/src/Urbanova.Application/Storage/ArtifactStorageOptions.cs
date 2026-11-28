namespace Urbanova.Application.Storage;

/// <summary>
/// Provider selection for binary artifact content. The value is configuration-driven, so local
/// development, Docker Compose, staging and production use the same code path.
/// </summary>
public enum ArtifactStorageProvider
{
    Local = 1,
    S3 = 2,
}

/// <summary>
/// Binds to the <c>ArtifactStorage</c> section. Only binary-provider settings live here;
/// artifact metadata, authorization, retention decisions and references stay in .NET.
/// </summary>
public sealed class ArtifactStorageOptions
{
    public const string SectionName = "ArtifactStorage";

    /// <summary>Local filesystem by default; S3 selection fails closed until its adapter lands.</summary>
    public ArtifactStorageProvider Provider { get; set; } = ArtifactStorageProvider.Local;

    /// <summary>Root for the filesystem provider. Relative paths resolve against the app base directory.</summary>
    public string LocalRootPath { get; set; } = "AppData/artifacts";

    /// <summary>Maximum accepted artifact size in bytes (measured, never trusted from the caller).</summary>
    public long MaxObjectBytes { get; set; } = 52_428_800; // 50 MB

    /// <summary>Exact media types or subtype wildcards (<c>image/*</c>). <c>*/*</c> is rejected.</summary>
    public List<string> AllowedContentTypes { get; set; } = [.. ArtifactContentTypes.DefaultAllowed];

    /// <summary>Settings for the future S3-compatible adapter; inert while the adapter is scaffolding.</summary>
    public S3CompatibleStorageOptions S3 { get; set; } = new();
}

/// <summary>
/// Non-secret S3-compatible configuration. Credentials are deliberately absent: a future adapter
/// must use the environment's credential chain (IAM role, workload identity, container secret).
/// </summary>
public sealed class S3CompatibleStorageOptions
{
    public string BucketName { get; set; } = string.Empty;

    public string Region { get; set; } = string.Empty;

    /// <summary>Optional custom endpoint for S3-compatible providers (MinIO, Ceph, ...).</summary>
    public string ServiceUrl { get; set; } = string.Empty;

    /// <summary>True for path-style addressing (typical for local S3-compatible services).</summary>
    public bool UsePathStyle { get; set; }

    /// <summary>Optional key prefix inside the bucket; tenant/project segments are appended.</summary>
    public string Prefix { get; set; } = string.Empty;
}
