namespace Urbanova.Application.AiEngine.Results;

/// <summary>
/// Stable internal failure categories for E4 result normalization. They describe a failure of the private AI Engine
/// result boundary only; they are not public problem codes, not AnalysisJob states and are not mapped to public
/// ProblemDetails in E4. A future Worker maps them deliberately.
/// </summary>
internal enum AiResultNormalizationFailureKind
{
    /// <summary>Response job id or result request id does not match the .NET-owned expectation, or is malformed.</summary>
    CorrelationMismatch,

    /// <summary>The envelope or result contract version is not the single supported Contract 2.0 version.</summary>
    UnsupportedContractVersion,

    /// <summary>A bounded identity value (tenant, engine version, analysis version, usage context) is malformed.</summary>
    InvalidIdentity,

    /// <summary>The input fingerprint is malformed or does not match an independently supplied expectation.</summary>
    InvalidFingerprint,

    /// <summary>The generated timestamp is missing, not offset-aware or not parseable.</summary>
    InvalidGeneratedTimestamp,

    /// <summary>The result status is undefined or inconsistent with the per-design statuses.</summary>
    InvalidStatus,

    /// <summary>A scientific section (designs, datasets, provider requests, comparison) is structurally invalid.</summary>
    InvalidScientificSection,

    /// <summary>A returned file metadata entry is unsafe or malformed. No file is opened or downloaded.</summary>
    InvalidFileManifest,

    /// <summary>A reported timing is malformed or negative/non-finite.</summary>
    InvalidTiming,

    /// <summary>An internal .NET safety bound was exceeded while normalizing parsed content.</summary>
    SafetyLimitExceeded,
}
