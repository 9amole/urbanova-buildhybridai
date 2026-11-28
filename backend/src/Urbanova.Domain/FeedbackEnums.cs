namespace Urbanova.Domain;

/// <summary>
/// Two-state feedback rating (FB FR 002, FB TC 002, FB TC 003).
/// </summary>
public enum FeedbackRating
{
    Positive = 1,
    Negative = 2
}

/// <summary>
/// Approved feedback categories (FB FR 003, FB BR 13, FB TC 006).
/// </summary>
public enum FeedbackCategory
{
    Helpful = 1,
    Inaccurate = 2,
    Unclear = 3,
    Incomplete = 4,
    Irrelevant = 5,
    Other = 6
}

/// <summary>
/// Feedback lifecycle status (FB FR 019, FB FR 020, FB BR 14).
/// </summary>
public enum FeedbackStatus
{
    New = 1,
    UnderReview = 2,
    Resolved = 3,
    Rejected = 4
}

/// <summary>
/// Administrative review outcomes (FB FR 022, FB BR 15, FB TC 026).
/// </summary>
public enum FeedbackReviewOutcome
{
    AcknowledgedFeedback = 1,
    ConfirmedProductIssue = 2,
    ConfirmedTechnicalIssue = 3,
    UnableToVerify = 4,
    NoActionRequired = 5,
    RequiresFurtherInvestigation = 6
}

/// <summary>
/// Supported source modules owning evaluated outputs (FB FR 008, FB TC 011).
/// </summary>
public enum FeedbackSourceModule
{
    Module5 = 5,
    Module6 = 6,
    Module7 = 7,
    Module8 = 8,
    Module9 = 9
}

/// <summary>
/// Supported output types evaluated by feedback (FB FR 005, FB TC 005).
/// </summary>
public enum FeedbackSourceOutputType
{
    Analysis = 1,
    Finding = 2,
    ScenarioComparison = 3,
    Recommendation = 4,
    Report = 5,
    Explanation = 6
}

/// <summary>
/// Optional administrative triage priority (FB FR 024).
/// </summary>
public enum FeedbackPriority
{
    Low = 1,
    Medium = 2,
    High = 3,
    Critical = 4
}
