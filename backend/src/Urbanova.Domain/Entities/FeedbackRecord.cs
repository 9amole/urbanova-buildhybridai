using Urbanova.Domain.Common;

namespace Urbanova.Domain.Entities;

/// <summary>
/// Core aggregate representing user feedback submitted against a system output (MOD 10, FB FR 001 - 040).
/// Preserves the original submission context, source reference, version, and administrative review lifecycle.
/// </summary>
public sealed class FeedbackRecord : EntityBase
{
    public Guid UserId { get; set; }
    public User? User { get; set; }

    public Guid? CompanyId { get; set; }
    public Company? Company { get; set; }

    public Guid ProjectId { get; set; }
    public Project? Project { get; set; }

    /// <summary>The module owning the output (Module5..Module9).</summary>
    public FeedbackSourceModule SourceModule { get; set; }

    /// <summary>Primary identifier of the evaluated output (Guid or stable external ID string).</summary>
    public string SourceOutputId { get; set; } = string.Empty;

    /// <summary>Type of output being evaluated (Analysis, Finding, ScenarioComparison, etc.).</summary>
    public FeedbackSourceOutputType SourceOutputType { get; set; }

    /// <summary>Version or methodology revision captured at submission time. Null if unavailable.</summary>
    public string? SourceVersion { get; set; }

    /// <summary>Feedback categorization (Helpful, Inaccurate, Unclear, Incomplete, Irrelevant, Other).</summary>
    public FeedbackCategory Category { get; set; }

    /// <summary>Positive or Negative evaluation (FB FR 002).</summary>
    public FeedbackRating Rating { get; set; }

    /// <summary>Optional descriptive comment from the submitting user.</summary>
    public string? Comment { get; set; }

    /// <summary>Current lifecycle status (New, UnderReview, Resolved, Rejected).</summary>
    public FeedbackStatus Status { get; set; } = FeedbackStatus.New;

    /// <summary>Optional administrative triage priority.</summary>
    public FeedbackPriority? Priority { get; set; }

    /// <summary>Administrative review outcome when investigated or resolved.</summary>
    public FeedbackReviewOutcome? ReviewOutcome { get; set; }

    /// <summary>Documented review reason or explanation from reviewer.</summary>
    public string? ReviewReason { get; set; }

    /// <summary>User ID of the reviewer who updated the status.</summary>
    public Guid? ReviewedBy { get; set; }

    /// <summary>Timestamp of the last review action.</summary>
    public DateTimeOffset? ReviewedAt { get; set; }

    /// <summary>Whether this record has been explicitly approved for future evaluation pipelines (FB FR 031).</summary>
    public bool IsApprovedForEvaluation { get; set; }

    /// <summary>User ID of reviewer who approved this record for evaluation.</summary>
    public Guid? EvaluationApprovedBy { get; set; }

    /// <summary>Timestamp when record was approved for evaluation.</summary>
    public DateTimeOffset? EvaluationApprovedAt { get; set; }

    /// <summary>Notes or justification for evaluation eligibility.</summary>
    public string? EvaluationNotes { get; set; }

    /// <summary>Optional client idempotency key to prevent accidental duplicate submissions (FB FR 018).</summary>
    public string? IdempotencyKey { get; set; }

    /// <summary>Flag indicating the source output has been superseded by a newer version (FB FR 012).</summary>
    public bool IsOutdatedOutput { get; set; }

    /// <summary>Flag indicating the original source output was deleted or is no longer accessible (FB FR 013).</summary>
    public bool IsSourceUnavailable { get; set; }

    /// <summary>Audit trail of all administrative status transitions (FB FR 025).</summary>
    public ICollection<FeedbackReviewHistory> ReviewHistories { get; set; } = new List<FeedbackReviewHistory>();
}
