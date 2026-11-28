using Urbanova.Domain;

namespace Urbanova.Application.Feedback;

/// <summary>
/// Domain state machine enforcing valid feedback status transitions and required review metadata (MOD 10, FB FR 020, FB FR 021, FB BR 14-16).
/// </summary>
public static class FeedbackStatusTransitionEngine
{
    public static void ValidateTransition(
        FeedbackStatus currentStatus,
        FeedbackStatus targetStatus,
        FeedbackReviewOutcome? outcome,
        string? reason)
    {
        if (currentStatus == targetStatus)
        {
            // Idempotent state re-assertion is permitted if metadata validation passes
            ValidateMetadataForStatus(targetStatus, outcome, reason);
            return;
        }

        bool isAllowed = (currentStatus, targetStatus) switch
        {
            (FeedbackStatus.New, FeedbackStatus.UnderReview) => true,
            (FeedbackStatus.New, FeedbackStatus.Rejected) => true,
            (FeedbackStatus.UnderReview, FeedbackStatus.Resolved) => true,
            (FeedbackStatus.UnderReview, FeedbackStatus.Rejected) => true,
            (FeedbackStatus.Resolved, FeedbackStatus.UnderReview) => true,
            (FeedbackStatus.Rejected, FeedbackStatus.UnderReview) => true,
            _ => false
        };

        if (!isAllowed)
        {
            throw FeedbackException.InvalidStatusTransition(
                $"Transition from '{currentStatus}' to '{targetStatus}' is not permitted.");
        }

        ValidateMetadataForStatus(targetStatus, outcome, reason);
    }

    private static void ValidateMetadataForStatus(
        FeedbackStatus status,
        FeedbackReviewOutcome? outcome,
        string? reason)
    {
        if (status == FeedbackStatus.Resolved)
        {
            if (!outcome.HasValue)
            {
                throw FeedbackException.MissingReviewOutcome(
                    "Resolving feedback requires a recorded review outcome.");
            }
        }
        else if (status == FeedbackStatus.Rejected)
        {
            if (string.IsNullOrWhiteSpace(reason))
            {
                throw FeedbackException.MissingReviewReason(
                    "Rejecting feedback requires a documented review reason.");
            }
        }
    }
}
