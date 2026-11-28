using System.Text.Json;
using System.Text.Json.Serialization;

namespace Urbanova.Application.AiEngine.Contract2;

/// <summary>
/// Private Contract 2.0 <c>AnalyseResponse</c> transport (upstream <c>urbanova.service.models.AnalyseResponse</c>,
/// strict <c>extra="forbid"</c>). <c>contract_version</c> must be <c>"2.0"</c>; unsupported versions are rejected.
/// Returned file metadata is preserved; no binary artifact content exists here. No artifact is written by E3.
/// </summary>
internal sealed class AiContractAnalyseResponse
{
    [JsonRequired]
    [JsonPropertyName("job_id")]
    public string JobId { get; set; } = string.Empty; // upstream UUID

    [JsonRequired]
    [JsonPropertyName("contract_version")]
    public string ContractVersion { get; set; } = string.Empty; // must equal "2.0"

    [JsonRequired]
    [JsonPropertyName("result")]
    public AiContractAnalysisResult Result { get; set; } = new();

    [JsonRequired]
    [JsonPropertyName("files")]
    public List<AiContractOutputFile> Files { get; set; } = []; // returned RELATIVE file metadata only

    [JsonRequired]
    [JsonPropertyName("timings")]
    public AiContractTimings Timings { get; set; } = new(); // when the service envelope provides them
}

/// <summary>
/// Private Contract 2.0 <c>AnalysisResult</c> (upstream result model; additive unknown members tolerated, required
/// members validated). All 14 upstream required scientific sections are preserved. Large scientific sections
/// (<c>designs</c>, <c>datasets</c>, <c>provider_requests</c>, <c>comparison</c>) are preserved verbatim as raw
/// JSON evidence; nothing scientific is discarded and no binary content is carried. <c>datasets</c> is upstream
/// additive-open; the rest are not re-typed by E3.
/// </summary>
internal sealed class AiContractAnalysisResult
{
    [JsonRequired]
    [JsonPropertyName("contract_version")]
    public string ContractVersion { get; set; } = string.Empty; // must equal "2.0"

    [JsonPropertyName("engine_version")]
    public string EngineVersion { get; set; } = string.Empty;

    [JsonPropertyName("analysis_version")]
    public string AnalysisVersion { get; set; } = string.Empty;

    [JsonPropertyName("request_id")]
    public string? RequestId { get; set; } // upstream nullable; E3 requires it to match the submitted correlation id

    [JsonPropertyName("input_fingerprint")]
    public string InputFingerprint { get; set; } = string.Empty; // upstream SHA-256 (16 hex); preserved verbatim

    [JsonPropertyName("generated_at")]
    public string GeneratedAt { get; set; } = string.Empty;

    [JsonRequired]
    [JsonPropertyName("usage_context")]
    public AiContractUsageContext UsageContext { get; set; }

    [JsonRequired]
    [JsonPropertyName("status")]
    public AiContractAnalysisStatus Status { get; set; }

    /// <summary>Required scientific section; preserved verbatim.</summary>
    [JsonRequired]
    [JsonPropertyName("designs")]
    public List<JsonElement> Designs { get; set; } = [];

    /// <summary>Required scientific section; preserved verbatim (upstream additive-open).</summary>
    [JsonRequired]
    [JsonPropertyName("datasets")]
    public List<JsonElement> Datasets { get; set; } = [];

    /// <summary>Required scientific section; preserved verbatim; secrets are redacted upstream.</summary>
    [JsonRequired]
    [JsonPropertyName("provider_requests")]
    public List<JsonElement> ProviderRequests { get; set; } = [];

    /// <summary>Required; nullable object; preserved verbatim.</summary>
    [JsonRequired]
    [JsonPropertyName("comparison")]
    public JsonElement? Comparison { get; set; }

    [JsonRequired]
    [JsonPropertyName("warnings")]
    public List<string> Warnings { get; set; } = [];

    [JsonRequired]
    [JsonPropertyName("limitations")]
    public List<string> Limitations { get; set; } = [];
}

/// <summary>Upstream <c>OutputFile</c> (strict): RELATIVE path + media type + byte count + sha256. Metadata only; no file content.</summary>
internal sealed class AiContractOutputFile
{
    [JsonRequired]
    [JsonPropertyName("path")]
    public string Path { get; set; } = string.Empty; // relative to output_prefix

    [JsonRequired]
    [JsonPropertyName("media_type")]
    public string MediaType { get; set; } = string.Empty;

    [JsonRequired]
    [JsonPropertyName("bytes")]
    public long Bytes { get; set; } // >= 0; required upstream (missing must not default to 0)

    [JsonRequired]
    [JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = string.Empty; // ^[0-9a-f]{64}$
}

/// <summary>Upstream <c>Timings</c> (strict): total_s &gt;= 0; per-module seconds map.</summary>
internal sealed class AiContractTimings
{
    [JsonRequired]
    [JsonPropertyName("total_s")]
    public double TotalS { get; set; }

    [JsonPropertyName("modules")]
    public Dictionary<string, double> Modules { get; set; } = []; // default {} upstream
}
