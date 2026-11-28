namespace Urbanova.Application.Analysis;

/// <summary>
/// Analysis execution request contract (AE FR 003, AE FR 004).
/// </summary>
public sealed record AnalyzeRequest(
    Guid FileId,
    Dictionary<string, double>? Parameters,
    string? AnalysisType = "HeatAnalysis",
    string? ClusteringMethod = null);

/// <summary>
/// Individual polygon classified value.
/// </summary>
public sealed record AreaValueDto(
    int PolygonIndex,
    double Area,
    double Value,
    string Classification);

/// <summary>
/// Clustered/grouped thermal zone produced by spatial adjacency grouping (AE FR 008, AE TC 013, AE TC 014).
/// </summary>
public sealed record ThermalZoneDto(
    int ZoneId,
    IReadOnlyList<int> PolygonIndices,
    double MeanTemperature,
    double TotalArea,
    string Classification,
    string GroupingMethod,
    string Status,
    string? LimitationReason = null);

/// <summary>
/// Pre-flight readiness check result for an environmental analysis (AE FR 002, BR 02, BR 03).
/// </summary>
public sealed record AnalysisReadinessDto(
    Guid ProjectId,
    string AnalysisType,
    bool IsReady,
    IReadOnlyList<string> MissingMandatoryInputs,
    IReadOnlyList<string> MissingOptionalInputs,
    IReadOnlyList<string> ValidationErrors,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Assumptions);

/// <summary>
/// Supported analysis descriptor DTO exposed by the analysis registry (AE FR 001, BR 01).
/// </summary>
public sealed record SupportedAnalysisTypeDto(
    string AnalysisType,
    string DisplayName,
    string Purpose,
    string Status,
    string ScientificValidationStatus,
    string? Metric,
    string? Unit,
    string? Method,
    string? MethodVersion,
    string? EngineName,
    IReadOnlyList<string> RequiredInputs,
    IReadOnlyList<string> OptionalInputs,
    IReadOnlyList<string> SupportedOutputs,
    IReadOnlyList<string> Prerequisites,
    IReadOnlyList<string> Limitations);

/// <summary>
/// Analysis run output response contract with full scientific provenance and metadata (AE FR 014, AE FR 018, AE FR 019).
/// </summary>
public sealed record AnalysisRunResponse(
    Guid RunId,
    Guid ProjectId,
    Guid? FileId,
    Guid? ScenarioId,
    string Status,
    string EngineName,
    string EngineVersion,
    string ConfigVersion,
    string InputHash,
    string Metric,
    string Unit,
    bool IsEstimated,
    IReadOnlyList<AreaValueDto> Values,
    IReadOnlyDictionary<string, int> ClassificationSummary,
    DateTimeOffset CreatedAt,
    string AnalysisType = "HeatAnalysis",
    bool IsCurrent = true,
    IReadOnlyList<ThermalZoneDto>? ThermalZones = null,
    IReadOnlyList<string>? Warnings = null,
    IReadOnlyList<string>? Assumptions = null,
    DateTimeOffset? CompletedAt = null);
