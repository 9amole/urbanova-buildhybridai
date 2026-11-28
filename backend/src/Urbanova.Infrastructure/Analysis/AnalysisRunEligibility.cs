using Urbanova.Domain;
using Urbanova.Domain.Analysis;
using Urbanova.Domain.Entities;

namespace Urbanova.Infrastructure.Analysis;

/// <summary>Why a run is not eligible for Module 7 use.</summary>
internal enum AnalysisRunIneligibility
{
    None,
    UnsupportedType,
    NotSucceeded,
    MissingResult,
    NotCurrent,
}

/// <summary>
/// Single Module 7 <em>basic</em> run-eligibility policy shared by recommendation
/// generation and report selection: enabled analysis type, successful status, a result
/// row, and currentness. Keeping one predicate prevents the two paths from drifting
/// apart (RE FR 001, RE FR 002, RE FR 011, RE BR 18).
/// <para>
/// This predicate deliberately does not perform Module 5 scientific validation or
/// inspect snapshot/result payload contents. Callers validate payload usability
/// separately and fail closed against the selected run; unusable payloads must never
/// cause a silent fallback to an older run.
/// </para>
/// </summary>
internal static class AnalysisRunEligibility
{
    public static AnalysisRunIneligibility Evaluate(IAnalysisRegistry registry, AnalysisRun run)
    {
        if (!IsSupportedType(registry, run.AnalysisType))
            return AnalysisRunIneligibility.UnsupportedType;
        if (run.Status != AnalysisStatus.Succeeded)
            return AnalysisRunIneligibility.NotSucceeded;
        if (run.Result is null)
            return AnalysisRunIneligibility.MissingResult;
        if (!run.IsCurrent)
            return AnalysisRunIneligibility.NotCurrent;
        return AnalysisRunIneligibility.None;
    }

    private static bool IsSupportedType(IAnalysisRegistry registry, string? analysisType) =>
        !string.IsNullOrWhiteSpace(analysisType) && registry.IsEnabled(analysisType);
}
