using Microsoft.EntityFrameworkCore;
using Urbanova.Application.Feedback;
using Urbanova.Application.Organizations;
using Urbanova.Domain;
using Urbanova.Infrastructure.Auth.Ownership;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.Infrastructure.Feedback;

public sealed class FeedbackAnalyticsService(
    AppDbContext db,
    IProjectAccessChecker accessChecker,
    IOrganizationService organizationService) : IFeedbackAnalyticsService
{
    private readonly record struct FeedbackItemSummary(
        FeedbackRating Rating,
        FeedbackStatus Status,
        FeedbackCategory Category,
        FeedbackSourceModule SourceModule);

    public async Task<FeedbackSummaryResponse> GetProjectSummaryAsync(
        Guid callerId,
        Guid projectId,
        CancellationToken ct = default)
    {
        var projectExists = await db.Projects.AsNoTracking().AnyAsync(p => p.Id == projectId, ct);
        if (!projectExists)
            throw FeedbackException.ProjectNotFound(projectId);

        if (!await accessChecker.CanAdminAsync(callerId, projectId, ct))
            throw FeedbackException.Forbidden("Project reviewer permissions required to view project feedback analytics.");

        var data = await db.FeedbackRecords.AsNoTracking()
            .Where(f => f.ProjectId == projectId)
            .Select(f => new FeedbackItemSummary(f.Rating, f.Status, f.Category, f.SourceModule))
            .ToListAsync(ct);

        return CalculateSummary(data);
    }

    public async Task<FeedbackSummaryResponse> GetOrganizationSummaryAsync(
        Guid callerId,
        Guid companyId,
        CancellationToken ct = default)
    {
        var role = await organizationService.GetCallerRoleAsync(companyId, callerId, ct);
        if (role is not (OrganizationRole.Owner or OrganizationRole.Admin))
            throw FeedbackException.Forbidden("Organization Admin or Owner permissions required to view organization feedback analytics.");

        var data = await db.FeedbackRecords.AsNoTracking()
            .Where(f => f.CompanyId == companyId)
            .Select(f => new FeedbackItemSummary(f.Rating, f.Status, f.Category, f.SourceModule))
            .ToListAsync(ct);

        return CalculateSummary(data);
    }

    private static FeedbackSummaryResponse CalculateSummary(
        IReadOnlyList<FeedbackItemSummary> feedback)
    {
        var count = feedback.Count;
        int positiveCount = 0;
        int negativeCount = 0;
        int unresolvedCount = 0;

        var categoryMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var moduleMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var statusMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in feedback)
        {
            if (item.Rating == FeedbackRating.Positive)
                positiveCount++;
            else if (item.Rating == FeedbackRating.Negative)
                negativeCount++;

            if (item.Status is FeedbackStatus.New or FeedbackStatus.UnderReview)
                unresolvedCount++;

            var catKey = item.Category.ToString();
            categoryMap[catKey] = categoryMap.TryGetValue(catKey, out var cVal) ? cVal + 1 : 1;

            var modKey = item.SourceModule.ToString();
            moduleMap[modKey] = moduleMap.TryGetValue(modKey, out var mVal) ? mVal + 1 : 1;

            var statKey = item.Status.ToString();
            statusMap[statKey] = statusMap.TryGetValue(statKey, out var sVal) ? sVal + 1 : 1;
        }

        // Zero-denominator defense (MOD 10, FB BR 30, MOD-10-ANALYTICS-V1)
        double positivePercentage = count == 0 ? 0.0 : Math.Round((double)positiveCount / count * 100.0, 2);
        double negativePercentage = count == 0 ? 0.0 : Math.Round((double)negativeCount / count * 100.0, 2);

        return new FeedbackSummaryResponse(
            count,
            positiveCount,
            negativeCount,
            positivePercentage,
            negativePercentage,
            unresolvedCount,
            categoryMap,
            moduleMap,
            statusMap);
    }
}
