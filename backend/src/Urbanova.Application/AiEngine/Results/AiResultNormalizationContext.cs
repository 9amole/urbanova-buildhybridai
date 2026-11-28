using Urbanova.Application.AiEngine.Contract2;

namespace Urbanova.Application.AiEngine.Results;

/// <summary>
/// Explicit .NET-owned context for E4 normalization. It contains only values that .NET already owns and that are
/// required to validate the private Engine result against .NET expectations. It is never populated from the
/// untrusted Engine response.
/// <para>
/// <see cref="ExpectedTenantId"/>, <see cref="ExpectedJobId"/> and <see cref="ExpectedRequestId"/> are the
/// orchestration identity used when the analyse call was submitted. <see cref="ExpectedOutputPrefix"/>, when
/// supplied, is checked against the computed private AI workspace prefix and is not authoritative.
/// <see cref="ExpectedInputFingerprint"/> is optional because .NET cannot currently recompute the Python-owned
/// fingerprint (see the E4 document); when it is absent only the upstream fingerprint format is enforced.
/// </para>
/// </summary>
internal sealed class AiResultNormalizationContext
{
    /// <summary>Tenant id used for the private AI workspace; upstream pattern <c>^[A-Za-z0-9_-]{1,64}$</c>.</summary>
    public required string ExpectedTenantId { get; init; }

    /// <summary>The AnalysisJob id that was submitted; a non-empty GUID.</summary>
    public required Guid ExpectedJobId { get; init; }

    /// <summary>The correlation id (<c>X-Request-Id</c>) that was submitted; <c>^[A-Za-z0-9._:-]{1,64}$</c>.</summary>
    public required string ExpectedRequestId { get; init; }

    /// <summary>The only supported private contract version. Defaults to <see cref="AiContract2.ContractVersion"/>.</summary>
    public string ExpectedContractVersion { get; init; } = AiContract2.ContractVersion;

    /// <summary>
    /// Optional independently supplied expected input fingerprint (16 lowercase hex). It must come from trusted
    /// orchestration, never from the response being validated. Not currently produced by .NET.
    /// </summary>
    public string? ExpectedInputFingerprint { get; init; }

    /// <summary>Optional claim of the private AI workspace prefix; checked, never authoritative.</summary>
    public string? ExpectedOutputPrefix { get; init; }
}
