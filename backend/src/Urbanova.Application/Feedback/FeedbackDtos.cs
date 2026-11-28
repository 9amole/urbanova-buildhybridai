using Urbanova.Domain;

namespace Urbanova.Application.Feedback;

public sealed record SubmitFeedbackRequest(
    FeedbackSourceModule SourceModule,
    string SourceOutputId,
    FeedbackSourceOutputType SourceOutputType,
    string? SourceVersion,
    FeedbackCategory Category,
    FeedbackRating Rating,
    string? Comment);

public sealed record FeedbackSubmissionResponse(
    Guid Id,
    Guid ProjectId,
    FeedbackStatus Status,
    FeedbackSourceModule SourceModule,
    string SourceOutputId,
    FeedbackSourceOutputType SourceOutputType,
    FeedbackCategory Category,
    FeedbackRating Rating,
    DateTimeOffset SubmittedAt);

public sealed record UpdateFeedbackStatusRequest(
    FeedbackStatus Status,
    FeedbackReviewOutcome? ReviewOutcome,
    string? ReviewReason,
    FeedbackPriority? Priority);

public sealed record ApproveFeedbackEvaluationRequest(
    string? EvaluationNotes);

public sealed record FeedbackFilterRequest(
    FeedbackStatus? Status = null,
    FeedbackSourceModule? SourceModule = null,
    FeedbackCategory? Category = null,
    FeedbackRating? Rating = null,
    DateTimeOffset? FromDate = null,
    DateTimeOffset? ToDate = null,
    int Page = 1,
    int PageSize = 20);

public sealed record FeedbackResponse(
    Guid Id,
    Guid ProjectId,
    Guid UserId,
    FeedbackSourceModule SourceModule,
    string SourceOutputId,
    FeedbackSourceOutputType SourceOutputType,
    string? SourceVersion,
    FeedbackCategory Category,
    FeedbackRating Rating,
    string? Comment,
    FeedbackStatus Status,
    FeedbackPriority? Priority,
    FeedbackReviewOutcome? ReviewOutcome,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record FeedbackReviewHistoryDto(
    Guid Id,
    FeedbackStatus PreviousStatus,
    FeedbackStatus NewStatus,
    Guid ReviewerId,
    FeedbackReviewOutcome? ReviewOutcome,
    string? ReviewReason,
    DateTimeOffset CreatedAt);

public sealed record FeedbackDetailResponse(
    Guid Id,
    Guid ProjectId,
    Guid? CompanyId,
    Guid UserId,
    FeedbackSourceModule SourceModule,
    string SourceOutputId,
    FeedbackSourceOutputType SourceOutputType,
    string? SourceVersion,
    FeedbackCategory Category,
    FeedbackRating Rating,
    string? Comment,
    FeedbackStatus Status,
    FeedbackPriority? Priority,
    FeedbackReviewOutcome? ReviewOutcome,
    string? ReviewReason,
    Guid? ReviewedBy,
    DateTimeOffset? ReviewedAt,
    bool IsApprovedForEvaluation,
    Guid? EvaluationApprovedBy,
    DateTimeOffset? EvaluationApprovedAt,
    string? EvaluationNotes,
    bool IsOutdatedOutput,
    bool IsSourceUnavailable,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<FeedbackReviewHistoryDto> ReviewHistories);

public sealed record FeedbackSummaryResponse(
    int TotalCount,
    int PositiveCount,
    int NegativeCount,
    double PositivePercentage,
    double NegativePercentage,
    int UnresolvedCount,
    IReadOnlyDictionary<string, int> CategoryBreakdown,
    IReadOnlyDictionary<string, int> ModuleBreakdown,
    IReadOnlyDictionary<string, int> StatusBreakdown);

public sealed record PagedFeedbackResult(
    IReadOnlyList<FeedbackResponse> Items,
    int TotalCount,
    int Page,
    int PageSize);
