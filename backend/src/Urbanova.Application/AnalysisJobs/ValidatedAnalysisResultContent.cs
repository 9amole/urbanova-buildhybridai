namespace Urbanova.Application.AnalysisJobs;

/// <summary>
/// Fully verified pipeline result payload, ready to be served as the HTTP response root.
/// Produced only after the persistence-boundary integrity checks, the strict schema 2.0
/// deserialization and the full contract validation all succeed; a partially verified payload
/// never reaches this type.
/// <para>
/// The UTF-8 bytes are serialized from the validated, typed pipeline response (same strict
/// options as the contract parser) so the served document is exactly a schema 2.0 payload —
/// never a wrapper, never the raw stored text, never a partially normalized document.
/// </para>
/// </summary>
public sealed class ValidatedAnalysisResultContent
{
    /// <summary>Takes ownership of the serialized payload; the caller must not mutate it after construction.</summary>
    public ValidatedAnalysisResultContent(byte[] utf8Json)
    {
        ArgumentNullException.ThrowIfNull(utf8Json);
        Utf8Json = utf8Json;
    }

    /// <summary>Serialized schema 2.0 pipeline response (strict JSON, UTF-8).</summary>
    public byte[] Utf8Json { get; }
}
