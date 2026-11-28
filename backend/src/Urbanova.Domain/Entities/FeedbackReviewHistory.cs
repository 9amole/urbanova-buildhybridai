using Urbanova.Domain.Common;

namespace Urbanova.Domain.Entities;

/// <summary>
/// Chronological, immutable audit record of a feedback status transition (FB FR 025, FB BR 24).
/// Preserves historical transparency without overwriting original submission content.
/// </summary>
public sealed class FeedbackReviewHistory : EntityBase
{
    public Guid FeedbackRecordId { get; set; }
    public FeedbackRecord? FeedbackRecord { get; set; }

    /// <summary>Status prior to transition.</summary>
    public FeedbackStatus PreviousStatus { get; set; }

    /// <summary>Status resulting from transition.</summary>
    public FeedbackStatus NewStatus { get; set; }

    /// <summary>User ID of the reviewer who authorized the transition.</summary>
    public Guid ReviewerId { get; set; }

    /// <summary>Recorded review outcome at the time of transition, if applicable.</summary>
    public FeedbackReviewOutcome? ReviewOutcome { get; set; }

    /// <summary>Reviewer reason or notes recorded during this transition.</summary>
    public string? ReviewReason { get; set; }
}
