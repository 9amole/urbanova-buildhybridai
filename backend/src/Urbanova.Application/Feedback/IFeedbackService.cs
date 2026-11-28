namespace Urbanova.Application.Feedback;

public interface IFeedbackService
{
    Task<FeedbackSubmissionResponse> SubmitFeedbackAsync(
        Guid userId,
        Guid projectId,
        SubmitFeedbackRequest request,
        string? idempotencyKey = null,
        CancellationToken ct = default);

    Task<PagedFeedbackResult> ListProjectFeedbackAsync(
        Guid userId,
        Guid projectId,
        FeedbackFilterRequest request,
        CancellationToken ct = default);

    Task<FeedbackDetailResponse> GetFeedbackByIdAsync(
        Guid userId,
        Guid feedbackId,
        CancellationToken ct = default);

    Task<FeedbackDetailResponse> UpdateFeedbackStatusAsync(
        Guid reviewerId,
        Guid feedbackId,
        UpdateFeedbackStatusRequest request,
        CancellationToken ct = default);

    Task<FeedbackDetailResponse> ApproveForEvaluationAsync(
        Guid reviewerId,
        Guid feedbackId,
        ApproveFeedbackEvaluationRequest request,
        CancellationToken ct = default);

    Task DeleteFeedbackAsync(
        Guid callerId,
        Guid feedbackId,
        CancellationToken ct = default);
}

public interface IFeedbackAnalyticsService
{
    Task<FeedbackSummaryResponse> GetProjectSummaryAsync(
        Guid callerId,
        Guid projectId,
        CancellationToken ct = default);

    Task<FeedbackSummaryResponse> GetOrganizationSummaryAsync(
        Guid callerId,
        Guid companyId,
        CancellationToken ct = default);
}
