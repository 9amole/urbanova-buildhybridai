namespace Urbanova.Domain.Analysis;

/// <summary>
/// Status of an analysis type in the system (AE FR 001, BR 01).
/// </summary>
public enum AnalysisTypeStatus
{
    Enabled,
    Planned,
    Unavailable,
    Unverified
}

/// <summary>
/// Immutable descriptor for an environmental/geometric analysis capability.
/// Governs what the engine advertises and executes (AE FR 001, BR 01, BR 04).
/// </summary>
public sealed record AnalysisTypeDescriptor(
    string AnalysisType,
    string DisplayName,
    string Purpose,
    AnalysisTypeStatus Status,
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
/// Explicit registry of all supported and candidate analyses (AE FR 001, BR 01).
/// </summary>
public interface IAnalysisRegistry
{
    IReadOnlyList<AnalysisTypeDescriptor> GetAll();

    AnalysisTypeDescriptor? TryGet(string analysisType);

    bool IsEnabled(string analysisType);
}
