using System.Text.Json;

namespace Urbanova.Application.AiEngine.Results;

/// <summary>
/// Transport-independent, effectively immutable internal result of a successfully parsed Contract 2.0 analyse
/// response. It carries no HttpClient, ASP.NET, EF Core, Infrastructure, Worker, storage-provider or database type,
/// no disposable stream and no binary artifact content. Retained scientific sections are cloned
/// <see cref="JsonElement"/> values owned by this object, not views over the E3 transport document.
/// <para>
/// This type is <b>not</b> a public API contract: it never enters a controller action or public OpenAPI. It is a
/// persistence-ready value model only; E4 does not persist it, does not map it to AnalysisJob state and does not
/// write or ingest artifacts.
/// </para>
/// </summary>
internal sealed class AiNormalizedAnalysisResult
{
    /// <summary>Canonical lowercase GUID (<c>D</c> format) of the AnalysisJob that was submitted.</summary>
    public required string JobId { get; init; }

    /// <summary>The correlation id echoed by the Engine and validated against .NET's submitted id.</summary>
    public required string RequestId { get; init; }

    /// <summary>Always the single supported Contract 2.0 version.</summary>
    public required string ContractVersion { get; init; }

    public required string EngineVersion { get; init; }

    public required string AnalysisVersion { get; init; }

    /// <summary>16 lowercase hex characters as emitted upstream; content integrity is not proven by format alone.</summary>
    public required string InputFingerprint { get; init; }

    /// <summary>Parsed offset-aware Engine generation instant.</summary>
    public required DateTimeOffset GeneratedAt { get; init; }

    /// <summary>The upstream timestamp text, preserved verbatim.</summary>
    public required string GeneratedAtRaw { get; init; }

    public required AiNormalizedUsageContext UsageContext { get; init; }

    /// <summary>The upstream status, preserved; never upgraded and never mapped to an AnalysisJob state.</summary>
    public required AiNormalizedResultStatus Status { get; init; }

    /// <summary>True only for <see cref="AiNormalizedResultStatus.Succeeded"/>.</summary>
    public required bool IsSuccessful { get; init; }

    /// <summary>
    /// True for succeeded and partially succeeded results (partial evidence is usable but incomplete); false for a
    /// failed result, which is never treated as a successful normalized analysis.
    /// </summary>
    public required bool HasUsableResult { get; init; }

    /// <summary>Per-design statuses in upstream order, used to prove status consistency.</summary>
    public required IReadOnlyList<AiNormalizedResultStatus> DesignStatuses { get; init; }

    /// <summary>
    /// Required scientific section preserved verbatim. Typed normalization is intentionally deferred because the
    /// upstream design model is large, additive-tolerant and scientific; re-typing it in E4 would risk altering
    /// values and would duplicate Python-owned semantics. Cloned, so it stays readable after transport disposal.
    /// </summary>
    public required IReadOnlyList<JsonElement> Designs { get; init; }

    /// <summary>Required dataset provenance, preserved verbatim (upstream additive-open). Cloned.</summary>
    public required IReadOnlyList<JsonElement> Datasets { get; init; }

    /// <summary>Required provider request evidence (outcomes, fallbacks, cache hits), preserved verbatim. Cloned.</summary>
    public required IReadOnlyList<JsonElement> ProviderRequests { get; init; }

    /// <summary>Required comparison section, or null when the Engine reported no comparison. Preserved verbatim.</summary>
    public JsonElement? Comparison { get; init; }

    /// <summary>Ordered, exact upstream warning text; duplicates preserved.</summary>
    public required IReadOnlyList<string> Warnings { get; init; }

    /// <summary>Ordered, exact upstream limitation text; duplicates preserved.</summary>
    public required IReadOnlyList<string> Limitations { get; init; }

    /// <summary>Metadata-only candidates; not stored artifacts and not proof that bytes exist.</summary>
    public required IReadOnlyList<AiArtifactCandidate> ArtifactCandidates { get; init; }

    public required AiNormalizedTimings Timings { get; init; }
}
