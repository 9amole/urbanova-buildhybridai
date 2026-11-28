namespace Urbanova.Application.Feedback;

public sealed class FeedbackException : Exception
{
    public string Code { get; }
    public int StatusCode { get; }

    public FeedbackException(string code, string message, int statusCode = 400)
        : base(message)
    {
        Code = code;
        StatusCode = statusCode;
    }

    public static FeedbackException NotFound(Guid id) =>
        new("FEEDBACK_NOT_FOUND", $"Feedback record '{id}' was not found.", 404);

    public static FeedbackException Forbidden(string? message = null) =>
        new("FEEDBACK_FORBIDDEN", message ?? "Caller does not have permission to perform this feedback operation.", 403);

    public static FeedbackException ProjectNotFound(Guid projectId) =>
        new("PROJECT_NOT_FOUND", $"Project '{projectId}' was not found.", 404);

    public static FeedbackException InvalidRating(string message) =>
        new("INVALID_FEEDBACK_RATING", message, 400);

    public static FeedbackException InvalidCategory(string message) =>
        new("INVALID_FEEDBACK_CATEGORY", message, 400);

    public static FeedbackException InvalidComment(string message) =>
        new("INVALID_FEEDBACK_COMMENT", message, 400);

    public static FeedbackException InvalidSourceCombination(string message) =>
        new("INVALID_SOURCE_COMBINATION", message, 400);

    public static FeedbackException InvalidStatusTransition(string message) =>
        new("INVALID_STATUS_TRANSITION", message, 400);

    public static FeedbackException MissingReviewReason(string message) =>
        new("MISSING_REVIEW_REASON", message, 400);

    public static FeedbackException MissingReviewOutcome(string message) =>
        new("MISSING_REVIEW_OUTCOME", message, 400);

    public static FeedbackException ProjectMismatch(string message) =>
        new("FEEDBACK_PROJECT_MISMATCH", message, 400);

    public static FeedbackException ConcurrencyConflict() =>
        new("FEEDBACK_CONCURRENCY_CONFLICT", "The feedback record was modified by another reviewer. Please refresh and retry.", 409);
}
