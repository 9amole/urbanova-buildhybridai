using System.Text.Json;

namespace Urbanova.Application.EngineWorkspaces;

/// <summary>
/// The engine workspace API (docs/ENGINE_WORKSPACE_API.md): the .NET backend keeps the project state, the stateless
/// S20 engine does the science. Every method is project-scoped; ownership is enforced by the controller
/// (<c>MustOwnProject</c>). Failures surface as <see cref="EngineWorkspaceException"/> with the documented codes.
/// </summary>
public interface IEngineWorkspaceService
{
    Task<EngineWorkspaceState> GetAsync(Guid projectId, CancellationToken ct = default);

    Task<EngineWorkspaceState> UploadPlanAsync(Guid projectId, EngineUpload file, string? epsg, string? design, CancellationToken ct = default);

    Task<EngineWorkspaceState> PutDesignAsync(Guid projectId, string designId, JsonElement features, CancellationToken ct = default);

    Task<EngineWorkspaceState> DeleteAlternativeAsync(Guid projectId, CancellationToken ct = default);

    Task<EngineWorkspaceState> ExtractRulesAsync(Guid projectId, EngineUpload file, CancellationToken ct = default);

    Task<EngineWorkspaceState> PutRulesAsync(Guid projectId, IReadOnlyList<EngineRuleInput> rules, CancellationToken ct = default);

    Task<EngineWorkspaceState> AnalyseAsync(Guid projectId, IReadOnlyList<string>? objectives, CancellationToken ct = default);

    Task<EngineWorkspaceState> ReportAsync(Guid projectId, string? lang, CancellationToken ct = default);

    Task<EngineReportFile> OpenReportAsync(Guid projectId, string lang, CancellationToken ct = default);
}

/// <summary>
/// Binds to the <c>EngineWorkspace</c> section. <see cref="TenantId"/> is sent to the engine as <c>tenant_id</c>
/// (cache isolation and logs only) and names the file-store folder; <see cref="FileStoreRoot"/> is the same folder as
/// the engine's <c>URBANOVA_FILESTORE=local</c> root, read to fetch and verify report PDFs.
/// </summary>
public sealed class EngineWorkspaceOptions
{
    public const string SectionName = "EngineWorkspace";

    public string TenantId { get; set; } = "local-dev";

    public string FileStoreRoot { get; set; } = string.Empty;
}

/// <summary>The error codes of docs/ENGINE_WORKSPACE_API.md (ProblemDetails <c>code</c> extension).</summary>
public static class EngineErrorCodes
{
    public const string EngineUnavailable = "engine_unavailable";
    public const string EngineBusy = "engine_busy";
    public const string EngineDeadline = "engine_deadline";
    public const string JobRunning = "job_running";
    public const string EngineRejected = "engine_rejected";
    public const string NoDesign = "no_design";
    public const string NoRun = "no_run";
    public const string ReportMismatch = "report_mismatch";

    /// <summary>Not in the first doc draft: the project has no site latitude/longitude (409).</summary>
    public const string NoSite = "no_site";

    /// <summary>Project not found (404).</summary>
    public const string NotFound = "not_found";
}

public sealed class EngineWorkspaceException : Exception
{
    public EngineWorkspaceException(
        string code,
        int status,
        string message,
        long? retryAfterSeconds = null,
        IReadOnlyList<EngineErrorDetail>? details = null,
        string? engineCode = null,
        Exception? inner = null)
        : base(message, inner)
    {
        Code = code;
        Status = status;
        RetryAfterSeconds = retryAfterSeconds;
        Details = details ?? [];
        EngineCode = engineCode;
    }

    public string Code { get; }

    public int Status { get; }

    public long? RetryAfterSeconds { get; }

    public IReadOnlyList<EngineErrorDetail> Details { get; }

    /// <summary>The engine's own error code (e.g. <c>invalid_request</c>, <c>busy</c>) when the engine answered.</summary>
    public string? EngineCode { get; }
}

/// <summary>One engine validation detail; <c>loc</c> segments are strings or integers, as the engine sends them.</summary>
public sealed record EngineErrorDetail(IReadOnlyList<JsonElement> Loc, string Msg);

/// <summary>An uploaded file, read by the service into memory once (the engine caps uploads at 25 MB).</summary>
public sealed record EngineUpload(string FileName, string? ContentType, Stream Content, long Length);

public sealed record EngineReportFile(Stream Content, string FileName, long Length);

// ------------------------------------------------------------------ the state object

public sealed class EngineWorkspaceState
{
    public Guid ProjectId { get; init; }

    public bool EngineReady { get; init; }

    public EngineSiteState? Site { get; init; }

    public IReadOnlyList<EngineDesign> Designs { get; init; } = [];

    public IReadOnlyList<EngineRule> Rules { get; init; } = [];

    public EngineRulesExtraction? RulesExtraction { get; init; }

    public EngineLastRun? LastRun { get; init; }

    public EngineReports Reports { get; init; } = new();
}

public sealed class EngineSiteState
{
    public double? Latitude { get; init; }

    public double? Longitude { get; init; }

    /// <summary>Project.Site.BoundaryGeoJson parsed (Polygon/MultiPolygon, or a Feature/FeatureCollection as stored), or null.</summary>
    public JsonElement? Boundary { get; init; }
}

public sealed class EngineDesign
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary><c>baseline</c> or <c>alternative</c>.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>GeoJSON FeatureCollection, unchanged (snake_case properties).</summary>
    public JsonElement Features { get; set; }

    /// <summary>The engine's extract-plan <c>summary</c>, unchanged; null for a design not produced by extract-plan.</summary>
    public JsonElement? Summary { get; set; }

    /// <summary>The engine's extract-plan <c>warnings</c>, unchanged.</summary>
    public JsonElement? Warnings { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class EngineRule
{
    public string Id { get; set; } = string.Empty;

    public string RuleType { get; set; } = string.Empty;

    public double? Value { get; set; }

    public string? Unit { get; set; }

    public int? Page { get; set; }

    public string? ExactText { get; set; }

    public string? Document { get; set; }

    /// <summary><c>engine</c>, <c>on_device</c>, <c>in_cloud</c> or <c>manual</c>.</summary>
    public string Origin { get; set; } = "manual";

    public string? Confidence { get; set; }

    public List<string> Notes { get; set; } = [];

    /// <summary><c>candidate</c>, <c>verified</c> or <c>rejected</c>.</summary>
    public string Status { get; set; } = "candidate";
}

/// <summary>PUT /engine/rules item. <see cref="Value"/> is raw JSON so a non-number is rejected with a clear error.</summary>
public sealed class EngineRuleInput
{
    public string? Id { get; set; }

    public string? RuleType { get; set; }

    public JsonElement? Value { get; set; }

    public string? Unit { get; set; }

    public int? Page { get; set; }

    public string? ExactText { get; set; }

    public string? Document { get; set; }

    public string? Origin { get; set; }

    public string? Confidence { get; set; }

    public List<string>? Notes { get; set; }

    public string? Status { get; set; }
}

public sealed class EngineRulesExtraction
{
    public int? Pages { get; set; }

    public JsonElement? PagesNotRead { get; set; }

    public JsonElement? PagesReadByOcr { get; set; }

    public JsonElement? Warnings { get; set; }

    public JsonElement? Conflicts { get; set; }

    public JsonElement? Issues { get; set; }

    public string? Document { get; set; }

    /// <summary>Every rule_type the engine returned in this extraction (accepted by PUT /engine/rules).</summary>
    public List<string> RuleTypes { get; set; } = [];

    public DateTimeOffset At { get; set; }
}

public sealed class EngineLastRun
{
    public DateTimeOffset At { get; init; }

    public string RequestId { get; init; } = string.Empty;

    public long DurationMs { get; init; }

    /// <summary><c>succeeded</c>, <c>partially_succeeded</c> or <c>failed</c>.</summary>
    public string Status { get; init; } = string.Empty;

    /// <summary>The engine analyse response body, unchanged.</summary>
    public JsonElement Response { get; init; }
}

public sealed class EngineReports
{
    public EngineReportInfo? En { get; init; }

    public EngineReportInfo? Ar { get; init; }
}

public sealed class EngineReportInfo
{
    public long Bytes { get; init; }

    public string Sha256 { get; init; } = string.Empty;

    public DateTimeOffset At { get; init; }
}

// ------------------------------------------------------------------ request bodies

public sealed class EnginePutDesignRequest
{
    public JsonElement Features { get; set; }
}

public sealed class EnginePutRulesRequest
{
    public List<EngineRuleInput>? Rules { get; set; }
}

public sealed class EngineAnalyseRequest
{
    public List<string>? Objectives { get; set; }
}

public sealed class EngineReportRequest
{
    public string? Lang { get; set; }
}
