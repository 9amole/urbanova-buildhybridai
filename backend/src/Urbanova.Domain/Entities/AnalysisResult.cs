using Urbanova.Domain.Common;

namespace Urbanova.Domain.Entities;

/// <summary>1:1 with AnalysisRun. ValuesJson holds heat values per design area (flexible by design).</summary>
public sealed class AnalysisResult : EntityBase
{
    public Guid AnalysisRunId { get; set; }

    public AnalysisRun? AnalysisRun { get; set; }

    public string Metric { get; set; } = string.Empty;

    public string Unit { get; set; } = string.Empty;

    public string ValuesJson { get; set; } = "{}";

    public string? ClassificationSummaryJson { get; set; }

    /// <summary>True until validated measurements replace MVP estimates.</summary>
    public bool IsEstimated { get; set; } = true;

    public string? MethodProvenance { get; set; }

    /// <summary>Clustered/grouped thermal zones JSON (AE FR 008, AE FR 014).</summary>
    public string? ThermalZonesJson { get; set; }

    /// <summary>Explicit warnings and scientific limitations JSON (AE FR 014, BR 07, BR 10).</summary>
    public string? WarningsJson { get; set; }

    /// <summary>Explicit calculation assumptions and parameter fallbacks JSON (AE FR 018, BR 06).</summary>
    public string? AssumptionsJson { get; set; }
}
