using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Application.Auth;
using Urbanova.Application.Feedback;
using Urbanova.Application.Projects;
using Urbanova.Domain;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Persistence;
using Xunit;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Round 4: Module 10 End-to-End Workflow &amp; Full System Integration Tests.
/// Executes end-to-end user workflows A through H covering feedback across Modules 5-9,
/// status review lifecycle, evaluation approval, and descriptive analytics aggregation.
/// </summary>
[Collection(IntegrationDbCollection.Name)]
public sealed class FeedbackEndToEndTests : IntegrationDbTestBase
{
    private readonly HttpClient _anon;

    public FeedbackEndToEndTests(IntegrationDbFixture fixture) : base(fixture)
    {
        _anon = CreateClient();
    }

    private AppDbContext CreateDbContext()
    {
        var scope = Factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<AppDbContext>();
    }

    private async Task<(HttpClient Client, AuthResponse Auth)> RegisterAsync(string? email = null)
    {
        email ??= $"e2e-user-{Guid.NewGuid():N}@urbanova.local";
        var res = await _anon.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, "Str0ng!Pass1", null));

        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var auth = (await res.Content.ReadFromJsonAsync<AuthResponse>())!;
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return (client, auth);
    }

    private async Task<ProjectResponse> CreateProjectAsync(HttpClient client, string name = "E2E Master Project")
    {
        var res = await client.PostAsJsonAsync(
            "/api/projects",
            new CreateProjectRequest(name, "Full Lifecycle Project", new SiteInput("789 Central Ave", null, null, null, "EPSG:4326", 2500.0)));

        res.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await res.Content.ReadFromJsonAsync<ProjectResponse>())!;
    }

    [Fact]
    public async Task WorkflowA_Module5HeatAnalysisFeedback_SubmitsSuccessfully()
    {
        var (client, _) = await RegisterAsync();
        var project = await CreateProjectAsync(client);

        var request = new SubmitFeedbackRequest(
            SourceModule: FeedbackSourceModule.Module5,
            SourceOutputId: "run-m5-777",
            SourceOutputType: FeedbackSourceOutputType.Analysis,
            SourceVersion: "0.1.0-mvp",
            Category: FeedbackCategory.Inaccurate,
            Rating: FeedbackRating.Negative,
            Comment: "Calculated land surface temp is 45C, expected 32C under full tree canopy.");

        var res = await client.PostAsJsonAsync($"/api/projects/{project.Id}/feedback", request);
        res.StatusCode.Should().Be(HttpStatusCode.Created);

        var response = (await res.Content.ReadFromJsonAsync<FeedbackSubmissionResponse>())!;
        response.ProjectId.Should().Be(project.Id);
        response.SourceModule.Should().Be(FeedbackSourceModule.Module5);
        response.SourceOutputType.Should().Be(FeedbackSourceOutputType.Analysis);
        response.Rating.Should().Be(FeedbackRating.Negative);
        response.Category.Should().Be(FeedbackCategory.Inaccurate);
        response.Status.Should().Be(FeedbackStatus.New);
    }

    [Fact]
    public async Task WorkflowB_Module6ScenarioComparisonFeedback_SubmitsSuccessfully()
    {
        var (client, _) = await RegisterAsync();
        var project = await CreateProjectAsync(client);

        var request = new SubmitFeedbackRequest(
            SourceModule: FeedbackSourceModule.Module6,
            SourceOutputId: "comparison-baseline-vs-greened",
            SourceOutputType: FeedbackSourceOutputType.ScenarioComparison,
            SourceVersion: "v1.2",
            Category: FeedbackCategory.Helpful,
            Rating: FeedbackRating.Positive,
            Comment: "Scenario comparison clearly illustrates thermal benefit of green roofs.");

        var res = await client.PostAsJsonAsync($"/api/projects/{project.Id}/feedback", request);
        res.StatusCode.Should().Be(HttpStatusCode.Created);

        var response = (await res.Content.ReadFromJsonAsync<FeedbackSubmissionResponse>())!;
        response.SourceModule.Should().Be(FeedbackSourceModule.Module6);
        response.SourceOutputType.Should().Be(FeedbackSourceOutputType.ScenarioComparison);
        response.Rating.Should().Be(FeedbackRating.Positive);
    }

    [Fact]
    public async Task WorkflowC_Module7RecommendationFeedback_SubmitsSuccessfully()
    {
        var (client, _) = await RegisterAsync();
        var project = await CreateProjectAsync(client);

        var request = new SubmitFeedbackRequest(
            SourceModule: FeedbackSourceModule.Module7,
            SourceOutputId: "rec-rule-green-buffer-01",
            SourceOutputType: FeedbackSourceOutputType.Recommendation,
            SourceVersion: null,
            Category: FeedbackCategory.Irrelevant,
            Rating: FeedbackRating.Negative,
            Comment: "High-density zoning restricts planting buffer in this designated alley.");

        var res = await client.PostAsJsonAsync($"/api/projects/{project.Id}/feedback", request);
        res.StatusCode.Should().Be(HttpStatusCode.Created);

        var response = (await res.Content.ReadFromJsonAsync<FeedbackSubmissionResponse>())!;
        response.SourceModule.Should().Be(FeedbackSourceModule.Module7);
        response.SourceOutputType.Should().Be(FeedbackSourceOutputType.Recommendation);
        response.Category.Should().Be(FeedbackCategory.Irrelevant);
    }

    [Fact]
    public async Task WorkflowD_Module8ReportFeedback_SubmitsSuccessfully()
    {
        var (client, _) = await RegisterAsync();
        var project = await CreateProjectAsync(client);

        var request = new SubmitFeedbackRequest(
            SourceModule: FeedbackSourceModule.Module8,
            SourceOutputId: "report-executive-summary-001",
            SourceOutputType: FeedbackSourceOutputType.Report,
            SourceVersion: "html-v2",
            Category: FeedbackCategory.Helpful,
            Rating: FeedbackRating.Positive,
            Comment: "Executive summary HTML report was immediately approved by city council.");

        var res = await client.PostAsJsonAsync($"/api/projects/{project.Id}/feedback", request);
        res.StatusCode.Should().Be(HttpStatusCode.Created);

        var response = (await res.Content.ReadFromJsonAsync<FeedbackSubmissionResponse>())!;
        response.SourceModule.Should().Be(FeedbackSourceModule.Module8);
        response.SourceOutputType.Should().Be(FeedbackSourceOutputType.Report);
        response.Rating.Should().Be(FeedbackRating.Positive);
    }

    [Fact]
    public async Task WorkflowE_Module9ExplanationFeedback_SubmitsSuccessfully()
    {
        var (client, _) = await RegisterAsync();
        var project = await CreateProjectAsync(client);

        var request = new SubmitFeedbackRequest(
            SourceModule: FeedbackSourceModule.Module9,
            SourceOutputId: "exp-thermal-classification-breakdown",
            SourceOutputType: FeedbackSourceOutputType.Explanation,
            SourceVersion: "exp-v1",
            Category: FeedbackCategory.Unclear,
            Rating: FeedbackRating.Negative,
            Comment: "Technical jargon in explanation could be simplified for client briefing.");

        var res = await client.PostAsJsonAsync($"/api/projects/{project.Id}/feedback", request);
        res.StatusCode.Should().Be(HttpStatusCode.Created);

        var response = (await res.Content.ReadFromJsonAsync<FeedbackSubmissionResponse>())!;
        response.SourceModule.Should().Be(FeedbackSourceModule.Module9);
        response.SourceOutputType.Should().Be(FeedbackSourceOutputType.Explanation);
        response.Category.Should().Be(FeedbackCategory.Unclear);
    }

    [Fact]
    public async Task WorkflowF_CompleteReviewLifecycle_TransitionsThroughStatesWithAuditing()
    {
        var (client, _) = await RegisterAsync();
        var project = await CreateProjectAsync(client);

        // 1. Submit feedback (Status: New)
        var submitRes = await client.PostAsJsonAsync(
            $"/api/projects/{project.Id}/feedback",
            new SubmitFeedbackRequest(
                FeedbackSourceModule.Module5,
                "run-lifecycle-1",
                FeedbackSourceOutputType.Analysis,
                "1.0",
                FeedbackCategory.Inaccurate,
                FeedbackRating.Negative,
                "Microclimate algorithm anomaly detected."));
        submitRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var feedback = (await submitRes.Content.ReadFromJsonAsync<FeedbackSubmissionResponse>())!;
        feedback.Status.Should().Be(FeedbackStatus.New);

        // 2. Transition New -> UnderReview
        var patch1 = await client.PatchAsJsonAsync(
            $"/api/feedback/{feedback.Id}/status",
            new UpdateFeedbackStatusRequest(
                Status: FeedbackStatus.UnderReview,
                ReviewOutcome: null,
                ReviewReason: "Triaged for simulation validation",
                Priority: FeedbackPriority.High));
        patch1.StatusCode.Should().Be(HttpStatusCode.OK);
        var detail1 = (await patch1.Content.ReadFromJsonAsync<FeedbackDetailResponse>())!;
        detail1.Status.Should().Be(FeedbackStatus.UnderReview);
        detail1.Priority.Should().Be(FeedbackPriority.High);
        detail1.ReviewHistories.Should().HaveCount(1);
        detail1.ReviewHistories[0].PreviousStatus.Should().Be(FeedbackStatus.New);
        detail1.ReviewHistories[0].NewStatus.Should().Be(FeedbackStatus.UnderReview);

        // 3. Transition UnderReview -> Resolved
        var patch2 = await client.PatchAsJsonAsync(
            $"/api/feedback/{feedback.Id}/status",
            new UpdateFeedbackStatusRequest(
                Status: FeedbackStatus.Resolved,
                ReviewOutcome: FeedbackReviewOutcome.ConfirmedProductIssue,
                ReviewReason: "Corrected solar irradiance boundary coefficient in core engine",
                Priority: FeedbackPriority.High));
        patch2.StatusCode.Should().Be(HttpStatusCode.OK);
        var detail2 = (await patch2.Content.ReadFromJsonAsync<FeedbackDetailResponse>())!;
        detail2.Status.Should().Be(FeedbackStatus.Resolved);
        detail2.ReviewOutcome.Should().Be(FeedbackReviewOutcome.ConfirmedProductIssue);
        detail2.ReviewHistories.Should().HaveCount(2);
        detail2.ReviewHistories[1].PreviousStatus.Should().Be(FeedbackStatus.UnderReview);
        detail2.ReviewHistories[1].NewStatus.Should().Be(FeedbackStatus.Resolved);
        detail2.ReviewHistories[1].ReviewOutcome.Should().Be(FeedbackReviewOutcome.ConfirmedProductIssue);

        // 4. Retrieve feedback details and verify persistence of audit trail
        var getRes = await client.GetAsync($"/api/feedback/{feedback.Id}");
        getRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var finalDetail = (await getRes.Content.ReadFromJsonAsync<FeedbackDetailResponse>())!;
        finalDetail.Status.Should().Be(FeedbackStatus.Resolved);
        finalDetail.ReviewHistories.Should().HaveCount(2);
    }

    [Fact]
    public async Task WorkflowG_EvaluationApproval_MarksRecordForBenchmarkPipeline()
    {
        var (client, _) = await RegisterAsync();
        var project = await CreateProjectAsync(client);

        var submitRes = await client.PostAsJsonAsync(
            $"/api/projects/{project.Id}/feedback",
            new SubmitFeedbackRequest(
                FeedbackSourceModule.Module5,
                "run-eval-bench",
                FeedbackSourceOutputType.Analysis,
                "1.0",
                FeedbackCategory.Inaccurate,
                FeedbackRating.Negative,
                "Ground truth physical sensor verified discrepancy."));
        submitRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var feedback = (await submitRes.Content.ReadFromJsonAsync<FeedbackSubmissionResponse>())!;

        // Approve for evaluation
        var approveRes = await client.PostAsJsonAsync(
            $"/api/feedback/{feedback.Id}/evaluation-approval",
            new ApproveFeedbackEvaluationRequest("Verified against on-site meteorological station readings. High value for calibration dataset."));
        approveRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var detail = (await approveRes.Content.ReadFromJsonAsync<FeedbackDetailResponse>())!;
        detail.IsApprovedForEvaluation.Should().BeTrue();
        detail.EvaluationApprovedBy.Should().NotBeNull();
        detail.EvaluationApprovedAt.Should().NotBeNull();
        detail.EvaluationNotes.Should().Contain("meteorological station readings");
    }

    [Fact]
    public async Task WorkflowH_AggregatedFeedbackReporting_CalculatesDescriptiveMetricsAccurately()
    {
        var (client, _) = await RegisterAsync();
        var project = await CreateProjectAsync(client);

        // Submit 4 feedback records: 3 Positive, 1 Negative
        // Record 1: Module 5, Helpful, Positive
        await client.PostAsJsonAsync($"/api/projects/{project.Id}/feedback",
            new SubmitFeedbackRequest(FeedbackSourceModule.Module5, "out-1", FeedbackSourceOutputType.Analysis, null, FeedbackCategory.Helpful, FeedbackRating.Positive, null));

        // Record 2: Module 6, Helpful, Positive
        await client.PostAsJsonAsync($"/api/projects/{project.Id}/feedback",
            new SubmitFeedbackRequest(FeedbackSourceModule.Module6, "out-2", FeedbackSourceOutputType.ScenarioComparison, null, FeedbackCategory.Helpful, FeedbackRating.Positive, null));

        // Record 3: Module 7, Incomplete, Positive
        await client.PostAsJsonAsync($"/api/projects/{project.Id}/feedback",
            new SubmitFeedbackRequest(FeedbackSourceModule.Module7, "out-3", FeedbackSourceOutputType.Recommendation, null, FeedbackCategory.Incomplete, FeedbackRating.Positive, null));

        // Record 4: Module 8, Inaccurate, Negative
        var res4 = await client.PostAsJsonAsync($"/api/projects/{project.Id}/feedback",
            new SubmitFeedbackRequest(FeedbackSourceModule.Module8, "out-4", FeedbackSourceOutputType.Report, null, FeedbackCategory.Inaccurate, FeedbackRating.Negative, null));
        var fb4 = (await res4.Content.ReadFromJsonAsync<FeedbackSubmissionResponse>())!;

        // Resolve Record 4 so only 3 remain unresolved
        await client.PatchAsJsonAsync($"/api/feedback/{fb4.Id}/status",
            new UpdateFeedbackStatusRequest(FeedbackStatus.UnderReview, null, null, null));
        await client.PatchAsJsonAsync($"/api/feedback/{fb4.Id}/status",
            new UpdateFeedbackStatusRequest(FeedbackStatus.Resolved, FeedbackReviewOutcome.ConfirmedProductIssue, "Resolved issue", null));

        // Query Project Summary
        var summaryRes = await client.GetAsync($"/api/projects/{project.Id}/feedback/summary");
        summaryRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var summary = (await summaryRes.Content.ReadFromJsonAsync<FeedbackSummaryResponse>())!;

        summary.TotalCount.Should().Be(4);
        summary.PositiveCount.Should().Be(3);
        summary.NegativeCount.Should().Be(1);
        summary.PositivePercentage.Should().Be(75.0);
        summary.NegativePercentage.Should().Be(25.0);
        summary.UnresolvedCount.Should().Be(3);

        summary.CategoryBreakdown.Should().ContainKey("Helpful").WhoseValue.Should().Be(2);
        summary.CategoryBreakdown.Should().ContainKey("Incomplete").WhoseValue.Should().Be(1);
        summary.CategoryBreakdown.Should().ContainKey("Inaccurate").WhoseValue.Should().Be(1);

        summary.ModuleBreakdown.Should().ContainKey("Module5").WhoseValue.Should().Be(1);
        summary.ModuleBreakdown.Should().ContainKey("Module6").WhoseValue.Should().Be(1);
        summary.ModuleBreakdown.Should().ContainKey("Module7").WhoseValue.Should().Be(1);
        summary.ModuleBreakdown.Should().ContainKey("Module8").WhoseValue.Should().Be(1);

        summary.StatusBreakdown.Should().ContainKey("New").WhoseValue.Should().Be(3);
        summary.StatusBreakdown.Should().ContainKey("Resolved").WhoseValue.Should().Be(1);
    }
}
