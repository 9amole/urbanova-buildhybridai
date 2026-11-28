namespace Urbanova.Application.Recommendations;

/// <summary>
/// Recommendation failures. Api maps: NOT_FOUND → 404, FORBIDDEN → 403,
/// NO_ANALYSIS → 400, NO_EVIDENCE → 422.
/// </summary>
public sealed class RecommendationException : Exception
{
    public string ErrorCode { get; }

    public RecommendationException(string errorCode, string message)
        : base(message)
    {
        ErrorCode = errorCode;
    }

    /// <summary>Preserves the causal chain when mapping a lower-level failure.</summary>
    public RecommendationException(string errorCode, string message, Exception inner)
        : base(message, inner)
    {
        ErrorCode = errorCode;
    }

    public static RecommendationException NotFound(Guid id) =>
        new("NOT_FOUND", $"Recommendation subject '{id}' was not found.");

    public static RecommendationException Forbidden() =>
        new("FORBIDDEN", "You do not have access to these recommendations.");

    public static RecommendationException NoAnalysis() =>
        new("NO_ANALYSIS", "Project has no succeeded current analysis to base recommendations on.");

    /// <summary>
    /// A run exists but is stale (RE FR 011, RE BR 18). Same existing NO_ANALYSIS
    /// client-error contract as the no-run case — no new status code or format.
    /// </summary>
    public static RecommendationException NoCurrentAnalysis(Guid runId) =>
        new("NO_ANALYSIS",
            $"Analysis run '{runId}' is not current; its result cannot back current recommendations. Re-run the analysis.");

    /// <summary>
    /// An explicitly requested run did not succeed. Same NO_ANALYSIS contract; the
    /// reason names the actual run state instead of the project-level generic message.
    /// </summary>
    public static RecommendationException RunNotSucceeded(Guid runId, Urbanova.Domain.AnalysisStatus status) =>
        new("NO_ANALYSIS",
            $"Analysis run '{runId}' did not succeed (status {status}); re-run the analysis to obtain a usable result.");

    /// <summary>
    /// An explicitly requested run has no stored result. Same NO_ANALYSIS contract;
    /// the reason names the actual run state instead of the project-level generic message.
    /// </summary>
    public static RecommendationException MissingResult(Guid runId) =>
        new("NO_ANALYSIS",
            $"Analysis run '{runId}' has no stored result; re-run the analysis to obtain a usable result.");

    public static RecommendationException UnsupportedAnalysis(string? analysisType) =>
        new("NO_ANALYSIS",
            $"Analysis type '{analysisType}' is not supported for recommendations.");

    /// <summary>
    /// The run's result or snapshot is unusable. Fail closed instead of substituting
    /// empty parameters or documented defaults (RE BR 17, RE FR 002, RE FR 026).
    /// </summary>
    public static RecommendationException UnusableAnalysis(Guid runId, string reason, Exception? inner = null) =>
        inner is null
            ? new("NO_ANALYSIS",
                $"Analysis run '{runId}' cannot be used for recommendations because {reason}.")
            : new("NO_ANALYSIS",
                $"Analysis run '{runId}' cannot be used for recommendations because {reason}.", inner);

    public static RecommendationException NoEvidence(string ruleCode) =>
        new("NO_EVIDENCE",
            $"No active evidence rule '{ruleCode}' backs this recommendation; generation is blocked.");
}
