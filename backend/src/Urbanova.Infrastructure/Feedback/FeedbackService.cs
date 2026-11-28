using Microsoft.EntityFrameworkCore;
using Urbanova.Application.Feedback;
using Urbanova.Application.Organizations;
using Urbanova.Domain;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Auth.Ownership;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.Infrastructure.Feedback;

public sealed class FeedbackService(
    AppDbContext db,
    IProjectAccessChecker accessChecker,
    IOrganizationService organizationService) : IFeedbackService
{
    public async Task<FeedbackSubmissionResponse> SubmitFeedbackAsync(
        Guid userId,
        Guid projectId,
        SubmitFeedbackRequest request,
        string? idempotencyKey = null,
        CancellationToken ct = default)
    {
        FeedbackValidators.ValidateSubmitRequest(request);
        FeedbackValidators.ValidateSourceCombination(request.SourceModule, request.SourceOutputType);

        var project = await db.Projects.AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => new { p.Id, p.CompanyId })
            .FirstOrDefaultAsync(ct);

        if (project is null)
            throw FeedbackException.ProjectNotFound(projectId);

        if (!await accessChecker.CanViewAsync(userId, projectId, ct))
            throw FeedbackException.Forbidden("Caller does not have view access to this project.");

        var trimmedKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim();
        if (trimmedKey != null)
        {
            var existing = await db.FeedbackRecords.AsNoTracking()
                .FirstOrDefaultAsync(f => f.UserId == userId && f.ProjectId == projectId && f.IdempotencyKey == trimmedKey, ct);

            if (existing != null)
            {
                return new FeedbackSubmissionResponse(
                    existing.Id,
                    existing.ProjectId,
                    existing.Status,
                    existing.SourceModule,
                    existing.SourceOutputId,
                    existing.SourceOutputType,
                    existing.Category,
                    existing.Rating,
                    existing.CreatedAt);
            }
        }

        var now = DateTimeOffset.UtcNow;
        var record = new FeedbackRecord
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            ProjectId = projectId,
            CompanyId = project.CompanyId,
            SourceModule = request.SourceModule,
            SourceOutputId = request.SourceOutputId.Trim(),
            SourceOutputType = request.SourceOutputType,
            SourceVersion = string.IsNullOrWhiteSpace(request.SourceVersion) ? null : request.SourceVersion.Trim(),
            Category = request.Category,
            Rating = request.Rating,
            Comment = string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim(),
            Status = FeedbackStatus.New,
            IdempotencyKey = trimmedKey,
            CreatedAt = now,
            UpdatedAt = now,
            CreatedBy = userId
        };

        db.FeedbackRecords.Add(record);
        await db.SaveChangesAsync(ct);

        return new FeedbackSubmissionResponse(
            record.Id,
            record.ProjectId,
            record.Status,
            record.SourceModule,
            record.SourceOutputId,
            record.SourceOutputType,
            record.Category,
            record.Rating,
            record.CreatedAt);
    }

    public async Task<PagedFeedbackResult> ListProjectFeedbackAsync(
        Guid userId,
        Guid projectId,
        FeedbackFilterRequest request,
        CancellationToken ct = default)
    {
        var projectExists = await db.Projects.AsNoTracking().AnyAsync(p => p.Id == projectId, ct);
        if (!projectExists)
            throw FeedbackException.ProjectNotFound(projectId);

        if (!await accessChecker.CanViewAsync(userId, projectId, ct))
            throw FeedbackException.Forbidden("Caller does not have access to view feedback for this project.");

        var query = db.FeedbackRecords.AsNoTracking().Where(f => f.ProjectId == projectId);

        if (request.Status.HasValue)
            query = query.Where(f => f.Status == request.Status.Value);

        if (request.SourceModule.HasValue)
            query = query.Where(f => f.SourceModule == request.SourceModule.Value);

        if (request.Category.HasValue)
            query = query.Where(f => f.Category == request.Category.Value);

        if (request.Rating.HasValue)
            query = query.Where(f => f.Rating == request.Rating.Value);

        if (request.FromDate.HasValue)
            query = query.Where(f => f.CreatedAt >= request.FromDate.Value);

        if (request.ToDate.HasValue)
            query = query.Where(f => f.CreatedAt <= request.ToDate.Value);

        var totalCount = await query.CountAsync(ct);

        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize is < 1 or > 100 ? 20 : request.PageSize;

        var items = await query
            .OrderByDescending(f => f.CreatedAt)
            .ThenByDescending(f => f.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(f => new FeedbackResponse(
                f.Id,
                f.ProjectId,
                f.UserId,
                f.SourceModule,
                f.SourceOutputId,
                f.SourceOutputType,
                f.SourceVersion,
                f.Category,
                f.Rating,
                f.Comment,
                f.Status,
                f.Priority,
                f.ReviewOutcome,
                f.CreatedAt,
                f.UpdatedAt))
            .ToListAsync(ct);

        return new PagedFeedbackResult(items, totalCount, page, pageSize);
    }

    public async Task<FeedbackDetailResponse> GetFeedbackByIdAsync(
        Guid userId,
        Guid feedbackId,
        CancellationToken ct = default)
    {
        var record = await db.FeedbackRecords
            .Include(f => f.ReviewHistories)
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == feedbackId, ct);

        if (record is null)
            throw FeedbackException.NotFound(feedbackId);

        if (!await accessChecker.CanViewAsync(userId, record.ProjectId, ct))
            throw FeedbackException.Forbidden("Caller does not have access to this feedback record.");

        return MapToDetailResponse(record);
    }

    public async Task<FeedbackDetailResponse> UpdateFeedbackStatusAsync(
        Guid reviewerId,
        Guid feedbackId,
        UpdateFeedbackStatusRequest request,
        CancellationToken ct = default)
    {
        var record = await db.FeedbackRecords
            .Include(f => f.ReviewHistories)
            .FirstOrDefaultAsync(f => f.Id == feedbackId, ct);

        if (record is null)
            throw FeedbackException.NotFound(feedbackId);

        if (!await accessChecker.CanAdminAsync(reviewerId, record.ProjectId, ct))
            throw FeedbackException.Forbidden("Reviewer permissions required to update feedback status.");

        FeedbackStatusTransitionEngine.ValidateTransition(
            record.Status,
            request.Status,
            request.ReviewOutcome,
            request.ReviewReason);

        var now = DateTimeOffset.UtcNow;
        var previousStatus = record.Status;

        var history = new FeedbackReviewHistory
        {
            Id = Guid.NewGuid(),
            FeedbackRecordId = record.Id,
            PreviousStatus = previousStatus,
            NewStatus = request.Status,
            ReviewerId = reviewerId,
            ReviewOutcome = request.ReviewOutcome,
            ReviewReason = string.IsNullOrWhiteSpace(request.ReviewReason) ? null : request.ReviewReason.Trim(),
            CreatedAt = now,
            UpdatedAt = now,
            CreatedBy = reviewerId
        };

        db.FeedbackReviewHistories.Add(history);

        record.Status = request.Status;
        if (request.ReviewOutcome.HasValue)
            record.ReviewOutcome = request.ReviewOutcome.Value;

        if (!string.IsNullOrWhiteSpace(request.ReviewReason))
            record.ReviewReason = request.ReviewReason.Trim();

        if (request.Priority.HasValue)
            record.Priority = request.Priority.Value;

        record.ReviewedBy = reviewerId;
        record.ReviewedAt = now;
        record.UpdatedAt = now;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw FeedbackException.ConcurrencyConflict();
        }

        return MapToDetailResponse(record);
    }

    public async Task<FeedbackDetailResponse> ApproveForEvaluationAsync(
        Guid reviewerId,
        Guid feedbackId,
        ApproveFeedbackEvaluationRequest request,
        CancellationToken ct = default)
    {
        var record = await db.FeedbackRecords
            .Include(f => f.ReviewHistories)
            .FirstOrDefaultAsync(f => f.Id == feedbackId, ct);

        if (record is null)
            throw FeedbackException.NotFound(feedbackId);

        if (!await accessChecker.CanAdminAsync(reviewerId, record.ProjectId, ct))
            throw FeedbackException.Forbidden("Reviewer permissions required to approve feedback for evaluation.");

        var now = DateTimeOffset.UtcNow;
        record.IsApprovedForEvaluation = true;
        record.EvaluationApprovedBy = reviewerId;
        record.EvaluationApprovedAt = now;
        record.EvaluationNotes = string.IsNullOrWhiteSpace(request.EvaluationNotes) ? null : request.EvaluationNotes.Trim();
        record.UpdatedAt = now;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw FeedbackException.ConcurrencyConflict();
        }

        return MapToDetailResponse(record);
    }

    public async Task DeleteFeedbackAsync(
        Guid callerId,
        Guid feedbackId,
        CancellationToken ct = default)
    {
        var record = await db.FeedbackRecords.FirstOrDefaultAsync(f => f.Id == feedbackId, ct);
        if (record is null)
            throw FeedbackException.NotFound(feedbackId);

        bool isOrgOwner = false;
        if (record.CompanyId.HasValue)
        {
            var role = await organizationService.GetCallerRoleAsync(record.CompanyId.Value, callerId, ct);
            isOrgOwner = (role == OrganizationRole.Owner);
        }
        else
        {
            isOrgOwner = await accessChecker.IsOwnerAsync(callerId, record.ProjectId, ct);
        }

        if (!isOrgOwner)
            throw FeedbackException.Forbidden("Only an Organization Owner can delete feedback records.");

        db.FeedbackRecords.Remove(record);
        await db.SaveChangesAsync(ct);
    }

    private static FeedbackDetailResponse MapToDetailResponse(FeedbackRecord record)
    {
        var histories = (record.ReviewHistories ?? Array.Empty<FeedbackReviewHistory>())
            .OrderBy(h => h.CreatedAt)
            .Select(h => new FeedbackReviewHistoryDto(
                h.Id,
                h.PreviousStatus,
                h.NewStatus,
                h.ReviewerId,
                h.ReviewOutcome,
                h.ReviewReason,
                h.CreatedAt))
            .ToList();

        return new FeedbackDetailResponse(
            record.Id,
            record.ProjectId,
            record.CompanyId,
            record.UserId,
            record.SourceModule,
            record.SourceOutputId,
            record.SourceOutputType,
            record.SourceVersion,
            record.Category,
            record.Rating,
            record.Comment,
            record.Status,
            record.Priority,
            record.ReviewOutcome,
            record.ReviewReason,
            record.ReviewedBy,
            record.ReviewedAt,
            record.IsApprovedForEvaluation,
            record.EvaluationApprovedBy,
            record.EvaluationApprovedAt,
            record.EvaluationNotes,
            record.IsOutdatedOutput,
            record.IsSourceUnavailable,
            record.CreatedAt,
            record.UpdatedAt,
            histories);
    }
}
