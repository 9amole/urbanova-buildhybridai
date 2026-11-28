namespace Urbanova.Application.AiEngine.Results;

/// <summary>
/// Transport-independent normalized result status. Exactly the three upstream Contract 2.0 literals are represented;
/// there is no public AnalysisJob status and no transition semantics in E4.
/// </summary>
internal enum AiNormalizedResultStatus
{
    Succeeded,
    PartiallySucceeded,
    Failed,
}

/// <summary>Transport-independent usage context (upstream <c>usage_context</c>).</summary>
internal enum AiNormalizedUsageContext
{
    NonCommercialEvaluation,
    Commercial,
}
