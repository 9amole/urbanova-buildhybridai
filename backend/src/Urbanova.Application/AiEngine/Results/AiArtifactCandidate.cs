namespace Urbanova.Application.AiEngine.Results;

/// <summary>
/// Metadata-only artifact candidate produced by E4. It is <b>not</b> a stored artifact, not proof that bytes exist,
/// not a B5 object key, not an artifact id, not a project id, not a signed URL and not an upload request. A future
/// Worker must still allocate .NET-owned B5 artifacts and verify bytes, size, hash and content type before any
/// candidate becomes trusted metadata.
/// </summary>
internal sealed class AiArtifactCandidate
{
    /// <summary>The upstream relative path, preserved exactly as returned (never joined to a local root).</summary>
    public required string RelativePath { get; init; }

    /// <summary>Untrusted media type metadata; validated only syntactically.</summary>
    public required string MediaType { get; init; }

    /// <summary>Reported byte length; the bytes are not present here and are not read.</summary>
    public required long ByteLength { get; init; }

    /// <summary>Reported lowercase SHA-256 hex digest; not verified against bytes in E4.</summary>
    public required string Sha256 { get; init; }

    /// <summary>Original manifest index; preserved so the upstream order remains traceable.</summary>
    public required int Order { get; init; }
}
