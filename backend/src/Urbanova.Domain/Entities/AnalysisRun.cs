using Urbanova.Domain.Common;

namespace Urbanova.Domain.Entities;

/// <summary>
/// Traceable analysis execution (PRD §10). Snapshot + hash + versions make results reproducible.
/// Same inputs + config => same InputHash => consistent results (determinism test, Phase 7).
/// </summary>
public sealed class AnalysisRun : EntityBase
{
    public Guid ProjectId { get; set; }

    public Project? Project { get; set; }

    public Guid? EngineeringFileId { get; set; }

    public EngineeringFile? EngineeringFile { get; set; }

    public Guid? ScenarioId { get; set; }

    public Scenario? Scenario { get; set; }

    /// <summary>
    /// Explicit analysis type key (AE FR 001, BR 01). Defaults to HeatAnalysis for Phase 1 MVP.
    /// </summary>
    public string AnalysisType { get; set; } = "HeatAnalysis";

    public string EngineName { get; set; } = string.Empty;

    public string EngineVersion { get; set; } = string.Empty;

    public string ConfigVersion { get; set; } = string.Empty;

    public string ConfigSnapshotJson { get; set; } = "{}";

    public string InputSnapshotJson { get; set; } = "{}";

    /// <summary>SHA-256 over canonicalized (inputs + config + engine version).</summary>
    public string InputHash { get; set; } = string.Empty;

    public AnalysisStatus Status { get; set; } = AnalysisStatus.Queued;

    public string? ErrorCode { get; set; }

    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>
    /// Indicates whether this run reflects the project's current site geometry and inputs.
    /// Marked false when project coordinates or boundaries change (PM FR 007 / PM TC 011).
    /// </summary>
    public bool IsCurrent { get; set; } = true;

    public AnalysisResult? Result { get; set; }
}
