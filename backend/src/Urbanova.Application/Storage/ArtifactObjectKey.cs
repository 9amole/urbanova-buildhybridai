namespace Urbanova.Application.Storage;

/// <summary>
/// Canonical, validated artifact object key:
/// <c>tenants/{tenantId:N}/projects/{projectId:N}/{kind}/{artifactId:N}{extension}</c>.
/// <para>
/// The key is generated from server-owned identifiers only; a caller's display file name never
/// becomes part of a path. Both tenant and project ids are mandatory, so a storage provider can
/// never be asked for an unscoped object. <see cref="Parse"/> accepts only the canonical form,
/// which makes persisted keys safe to rehydrate without re-normalizing.
/// </para>
/// </summary>
public sealed class ArtifactObjectKey : IEquatable<ArtifactObjectKey>
{
    public const string RootSegment = "tenants";
    public const string ProjectsSegment = "projects";

    private const int MaxValueLength = 512;
    private const int MaxExtensionLength = 16;

    private ArtifactObjectKey(
        string value,
        Guid tenantId,
        Guid projectId,
        ArtifactKind kind,
        Guid artifactId,
        string extension)
    {
        Value = value;
        TenantId = tenantId;
        ProjectId = projectId;
        Kind = kind;
        ArtifactId = artifactId;
        Extension = extension;
    }

    public string Value { get; }

    public Guid TenantId { get; }

    public Guid ProjectId { get; }

    public ArtifactKind Kind { get; }

    public Guid ArtifactId { get; }

    /// <summary>Empty or a lowercase dot-prefixed extension such as <c>.json</c>.</summary>
    public string Extension { get; }

    public string Name => $"{ArtifactId:N}{Extension}";

    public static ArtifactObjectKey For(
        ArtifactScope scope,
        ArtifactKind kind,
        Guid artifactId,
        string? extension = null)
    {
        if (scope.TenantId == Guid.Empty)
            throw ArtifactStorageException.InvalidScope("TenantId must not be empty.");
        if (scope.ProjectId == Guid.Empty)
            throw ArtifactStorageException.InvalidScope("ProjectId must not be empty.");
        if (!Enum.IsDefined(kind))
            throw ArtifactStorageException.InvalidRequest("Artifact kind is not recognized.");
        if (artifactId == Guid.Empty)
            throw ArtifactStorageException.InvalidRequest("ArtifactId must not be empty.");

        var normalizedExtension = NormalizeExtension(extension);
        var value = BuildValue(scope.TenantId, scope.ProjectId, kind, artifactId, normalizedExtension);
        return new ArtifactObjectKey(
            value, scope.TenantId, scope.ProjectId, kind, artifactId, normalizedExtension);
    }

    /// <summary>
    /// Parses a persisted key. Whitespace, uppercase hex, non-canonical extensions, traversal
    /// segments and any other deviation from the generated layout are rejected.
    /// </summary>
    public static ArtifactObjectKey Parse(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw ArtifactStorageException.InvalidObjectKey("A key is required.");
        if (value.Length > MaxValueLength)
            throw ArtifactStorageException.InvalidObjectKey("The key is too long.");
        if (value.Contains('\\') || value.Contains("//", StringComparison.Ordinal))
            throw ArtifactStorageException.InvalidObjectKey("The key contains an invalid separator.");

        var segments = value.Split('/');
        if (segments.Length != 6
            || !string.Equals(segments[0], RootSegment, StringComparison.Ordinal)
            || !string.Equals(segments[2], ProjectsSegment, StringComparison.Ordinal))
        {
            throw ArtifactStorageException.InvalidObjectKey(
                "The key must use tenants/{tenantId}/projects/{projectId}/{kind}/{artifactId}{extension}.");
        }

        if (!Guid.TryParseExact(segments[1], "N", out var tenantId) || tenantId == Guid.Empty)
            throw ArtifactStorageException.InvalidObjectKey("The tenant segment is not a non-empty GUID.");
        if (!Guid.TryParseExact(segments[3], "N", out var projectId) || projectId == Guid.Empty)
            throw ArtifactStorageException.InvalidObjectKey("The project segment is not a non-empty GUID.");
        if (!TryParseKindSegment(segments[4], out var kind))
            throw ArtifactStorageException.InvalidObjectKey("The artifact kind segment is not recognized.");

        var name = segments[5];
        var extensionStart = name.IndexOf('.');
        var idSegment = extensionStart < 0 ? name : name[..extensionStart];
        var extension = extensionStart < 0 ? string.Empty : name[extensionStart..];

        if (!Guid.TryParseExact(idSegment, "N", out var artifactId) || artifactId == Guid.Empty)
            throw ArtifactStorageException.InvalidObjectKey("The artifact segment is not a non-empty GUID.");
        if (!string.Equals(extension, NormalizeExtension(extension), StringComparison.Ordinal))
            throw ArtifactStorageException.InvalidObjectKey("The key is not in canonical form.");

        var canonical = BuildValue(tenantId, projectId, kind, artifactId, extension);
        if (!string.Equals(value, canonical, StringComparison.Ordinal))
            throw ArtifactStorageException.InvalidObjectKey("The key is not in canonical form.");

        return new ArtifactObjectKey(canonical, tenantId, projectId, kind, artifactId, extension);
    }

    public static string KindSegment(ArtifactKind kind) => kind switch
    {
        ArtifactKind.AnalysisOutput => "analysis-output",
        ArtifactKind.Report => "report",
        ArtifactKind.GeneratedFile => "generated-file",
        ArtifactKind.OcrArtifact => "ocr-artifact",
        ArtifactKind.Image => "image",
        ArtifactKind.ExportedDocument => "exported-document",
        ArtifactKind.AiArtifact => "ai-artifact",
        _ => throw ArtifactStorageException.InvalidRequest("Artifact kind is not recognized."),
    };

    public static bool TryParseKindSegment(string? segment, out ArtifactKind kind)
    {
        switch (segment)
        {
            case "analysis-output": kind = ArtifactKind.AnalysisOutput; return true;
            case "report": kind = ArtifactKind.Report; return true;
            case "generated-file": kind = ArtifactKind.GeneratedFile; return true;
            case "ocr-artifact": kind = ArtifactKind.OcrArtifact; return true;
            case "image": kind = ArtifactKind.Image; return true;
            case "exported-document": kind = ArtifactKind.ExportedDocument; return true;
            case "ai-artifact": kind = ArtifactKind.AiArtifact; return true;
            default: kind = default; return false;
        }
    }

    public bool Equals(ArtifactObjectKey? other) =>
        other is not null && string.Equals(Value, other.Value, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is ArtifactObjectKey other && Equals(other);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    public override string ToString() => Value;

    private static string BuildValue(
        Guid tenantId, Guid projectId, ArtifactKind kind, Guid artifactId, string extension) =>
        $"{RootSegment}/{tenantId:N}/{ProjectsSegment}/{projectId:N}/{KindSegment(kind)}/{artifactId:N}{extension}";

    private static string NormalizeExtension(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
            return string.Empty;

        var value = extension.Trim();
        if (!value.StartsWith('.'))
            value = "." + value;

        var body = value[1..];
        if (body.Length is 0 or > MaxExtensionLength)
            throw ArtifactStorageException.InvalidObjectKey("The extension length is invalid.");
        if (!body.All(char.IsAsciiLetterOrDigit))
            throw ArtifactStorageException.InvalidObjectKey("The extension contains invalid characters.");

        return "." + body.ToLowerInvariant();
    }
}
