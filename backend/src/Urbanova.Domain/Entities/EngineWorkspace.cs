using Urbanova.Domain.Common;

namespace Urbanova.Domain.Entities;

/// <summary>
/// The S20 engine workspace of one project (one row per <see cref="Project"/>): the reviewed designs, the planning
/// rules, the last rules extraction, the last analyse run and the report metadata. The engine itself is stateless;
/// this row is the state the frontend works on. JSON columns hold the shapes documented in
/// <c>docs/ENGINE_WORKSPACE_API.md</c>; engine payloads inside them are stored unchanged (snake_case).
/// Concurrency: <see cref="EntityBase.RowVersion"/>.
/// </summary>
public sealed class EngineWorkspace : EntityBase
{
    public Guid ProjectId { get; set; }

    public Project? Project { get; set; }

    /// <summary>JSON array of designs (baseline, optional alternative).</summary>
    public string? DesignsJson { get; set; }

    /// <summary>JSON array of rules (candidate / verified / rejected).</summary>
    public string? RulesJson { get; set; }

    /// <summary>JSON object: the last extract-rules summary (pages, pages not read, warnings, document, ...).</summary>
    public string? RulesExtractionJson { get; set; }

    /// <summary>JSON object: the last analyse run (request sent, engine response unchanged, timings, ids).</summary>
    public string? LastRunJson { get; set; }

    public DateTimeOffset? LastRunAt { get; set; }

    /// <summary>JSON object keyed by language (en, ar): stored report PDF metadata.</summary>
    public string? ReportsJson { get; set; }
}
