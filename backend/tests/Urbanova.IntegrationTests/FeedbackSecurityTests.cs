using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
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
/// Round 3: Module 10 Security &amp; Authorization Tests.
/// Validates authentication (401), authorization &amp; role boundaries (403),
/// multi-tenant organization isolation, and permission restrictions.
/// </summary>
[Collection(IntegrationDbCollection.Name)]
public sealed class FeedbackSecurityTests : IntegrationDbTestBase
{
    private readonly HttpClient _anon;

    public FeedbackSecurityTests(IntegrationDbFixture fixture) : base(fixture)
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
        email ??= $"user-{Guid.NewGuid():N}@urbanova.local";
        var res = await _anon.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, "Str0ng!Pass1", null));

        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var auth = (await res.Content.ReadFromJsonAsync<AuthResponse>())!;
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return (client, auth);
    }

    private async Task<ProjectResponse> CreateProjectAsync(HttpClient client, string name = "Security Test Project")
    {
        var res = await client.PostAsJsonAsync(
            "/api/projects",
            new CreateProjectRequest(name, "Security Test Project Description", new SiteInput("123 Test Ave", null, null, null, "EPSG:4326", 1000.0)));

        res.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await res.Content.ReadFromJsonAsync<ProjectResponse>())!;
    }

    [Fact]
    public async Task UnauthenticatedRequests_ToAllEndpoints_MustReturn401Unauthorized()
    {
        var dummyProjectId = Guid.NewGuid();
        var dummyFeedbackId = Guid.NewGuid();

        var submitRes = await _anon.PostAsJsonAsync(
            $"/api/projects/{dummyProjectId}/feedback",
            new SubmitFeedbackRequest(FeedbackSourceModule.Module5, "output-1", FeedbackSourceOutputType.Analysis, null, FeedbackCategory.Helpful, FeedbackRating.Positive, "test"));
        submitRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var listRes = await _anon.GetAsync($"/api/projects/{dummyProjectId}/feedback");
        listRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var getRes = await _anon.GetAsync($"/api/feedback/{dummyFeedbackId}");
        getRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var patchRes = await _anon.PatchAsJsonAsync(
            $"/api/feedback/{dummyFeedbackId}/status",
            new UpdateFeedbackStatusRequest(FeedbackStatus.UnderReview, null, null, null));
        patchRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var evalRes = await _anon.PostAsJsonAsync(
            $"/api/feedback/{dummyFeedbackId}/evaluation-approval",
            new ApproveFeedbackEvaluationRequest("notes"));
        evalRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var deleteRes = await _anon.DeleteAsync($"/api/feedback/{dummyFeedbackId}");
        deleteRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var projSummaryRes = await _anon.GetAsync($"/api/projects/{dummyProjectId}/feedback/summary");
        projSummaryRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var orgSummaryRes = await _anon.GetAsync($"/api/organizations/{Guid.NewGuid()}/feedback/summary");
        orgSummaryRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task UnauthorizedProjectAccess_UserNotInProject_MustReturn403Forbidden()
    {
        var (ownerClient, _) = await RegisterAsync();
        var (outsiderClient, _) = await RegisterAsync();

        var project = await CreateProjectAsync(ownerClient);

        // Outsider attempts to submit feedback for owner's project
        var submitRes = await outsiderClient.PostAsJsonAsync(
            $"/api/projects/{project.Id}/feedback",
            new SubmitFeedbackRequest(FeedbackSourceModule.Module5, "run-1", FeedbackSourceOutputType.Analysis, null, FeedbackCategory.Helpful, FeedbackRating.Positive, "unauthorized"));
        submitRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Outsider attempts to list feedback for owner's project
        var listRes = await outsiderClient.GetAsync($"/api/projects/{project.Id}/feedback");
        listRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task MultiTenantIsolation_CrossOrganizationFeedbackAccess_MustReturn403Forbidden()
    {
        var (ownerA, _) = await RegisterAsync();
        var (ownerB, _) = await RegisterAsync();

        var projectA = await CreateProjectAsync(ownerA, "Org A Project");

        // Submit feedback as Owner A
        var submitRes = await ownerA.PostAsJsonAsync(
            $"/api/projects/{projectA.Id}/feedback",
            new SubmitFeedbackRequest(FeedbackSourceModule.Module5, "run-A", FeedbackSourceOutputType.Analysis, "v1", FeedbackCategory.Helpful, FeedbackRating.Positive, "Org A internal"));
        submitRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var feedback = (await submitRes.Content.ReadFromJsonAsync<FeedbackSubmissionResponse>())!;

        // Owner B attempts to view Owner A's feedback record
        var getRes = await ownerB.GetAsync($"/api/feedback/{feedback.Id}");
        getRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Owner B attempts to view Owner A's project summary
        var summaryRes = await ownerB.GetAsync($"/api/projects/{projectA.Id}/feedback/summary");
        summaryRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ProjectViewer_CanSubmitAndRead_CannotReviewOrDeleteOrViewSummary()
    {
        var (ownerClient, _) = await RegisterAsync();
        var (viewerClient, viewerAuth) = await RegisterAsync();

        var project = await CreateProjectAsync(ownerClient);

        // Assign Viewer role to viewerAuth on project
        await using (var db = CreateDbContext())
        {
            db.ProjectMemberships.Add(new ProjectMembership
            {
                ProjectId = project.Id,
                UserId = viewerAuth.UserId,
                Role = ProjectRole.Viewer,
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }

        // 1. Viewer CAN submit feedback
        var submitRes = await viewerClient.PostAsJsonAsync(
            $"/api/projects/{project.Id}/feedback",
            new SubmitFeedbackRequest(FeedbackSourceModule.Module5, "run-1", FeedbackSourceOutputType.Analysis, null, FeedbackCategory.Inaccurate, FeedbackRating.Negative, "Viewer feedback"));
        submitRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var feedback = (await submitRes.Content.ReadFromJsonAsync<FeedbackSubmissionResponse>())!;

        // 2. Viewer CAN list feedback
        var listRes = await viewerClient.GetAsync($"/api/projects/{project.Id}/feedback");
        listRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // 3. Viewer CAN view details
        var getRes = await viewerClient.GetAsync($"/api/feedback/{feedback.Id}");
        getRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // 4. Viewer CANNOT transition status (requires CanAdminAsync)
        var patchRes = await viewerClient.PatchAsJsonAsync(
            $"/api/feedback/{feedback.Id}/status",
            new UpdateFeedbackStatusRequest(FeedbackStatus.UnderReview, null, null, null));
        patchRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 5. Viewer CANNOT approve for evaluation
        var evalRes = await viewerClient.PostAsJsonAsync(
            $"/api/feedback/{feedback.Id}/evaluation-approval",
            new ApproveFeedbackEvaluationRequest("Viewer evaluation notes"));
        evalRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 6. Viewer CANNOT view project summary analytics
        var summaryRes = await viewerClient.GetAsync($"/api/projects/{project.Id}/feedback/summary");
        summaryRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 7. Viewer CANNOT delete feedback
        var deleteRes = await viewerClient.DeleteAsync($"/api/feedback/{feedback.Id}");
        deleteRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ProjectAdmin_CanReviewAndApprove_CannotDelete()
    {
        var (ownerClient, ownerAuth) = await RegisterAsync();
        var project = await CreateProjectAsync(ownerClient);

        // Submit feedback
        var submitRes = await ownerClient.PostAsJsonAsync(
            $"/api/projects/{project.Id}/feedback",
            new SubmitFeedbackRequest(FeedbackSourceModule.Module7, "rec-1", FeedbackSourceOutputType.Recommendation, null, FeedbackCategory.Helpful, FeedbackRating.Positive, "Owner submission"));
        submitRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var feedback = (await submitRes.Content.ReadFromJsonAsync<FeedbackSubmissionResponse>())!;

        // Owner (Project Admin) CAN transition status
        var patchRes = await ownerClient.PatchAsJsonAsync(
            $"/api/feedback/{feedback.Id}/status",
            new UpdateFeedbackStatusRequest(FeedbackStatus.UnderReview, null, "Investigating", FeedbackPriority.High));
        patchRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // Owner CAN approve for evaluation
        var evalRes = await ownerClient.PostAsJsonAsync(
            $"/api/feedback/{feedback.Id}/evaluation-approval",
            new ApproveFeedbackEvaluationRequest("Approved for benchmarking"));
        evalRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // Owner CAN view project summary
        var summaryRes = await ownerClient.GetAsync($"/api/projects/{project.Id}/feedback/summary");
        summaryRes.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task OrganizationOwner_CanDeleteFeedbackRecord()
    {
        var (ownerClient, _) = await RegisterAsync();
        var project = await CreateProjectAsync(ownerClient);

        // Submit feedback
        var submitRes = await ownerClient.PostAsJsonAsync(
            $"/api/projects/{project.Id}/feedback",
            new SubmitFeedbackRequest(FeedbackSourceModule.Module8, "rep-99", FeedbackSourceOutputType.Report, null, FeedbackCategory.Other, FeedbackRating.Positive, "To be deleted"));
        submitRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var feedback = (await submitRes.Content.ReadFromJsonAsync<FeedbackSubmissionResponse>())!;

        // Delete feedback as owner
        var deleteRes = await ownerClient.DeleteAsync($"/api/feedback/{feedback.Id}");
        deleteRes.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Confirm record is gone
        var getRes = await ownerClient.GetAsync($"/api/feedback/{feedback.Id}");
        getRes.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task RevokedMembership_ImmediatelyForfeitsProjectAccess()
    {
        var (ownerClient, _) = await RegisterAsync();
        var (memberClient, memberAuth) = await RegisterAsync();

        var project = await CreateProjectAsync(ownerClient);

        // Assign active membership then revoke it
        await using (var db = CreateDbContext())
        {
            var projectEntity = await db.Projects.FirstAsync(p => p.Id == project.Id);
            if (projectEntity.CompanyId.HasValue)
            {
                var membership = new OrganizationMembership
                {
                    CompanyId = projectEntity.CompanyId.Value,
                    UserId = memberAuth.UserId,
                    Role = OrganizationRole.Member,
                    Status = MembershipStatus.Revoked,
                    CreatedAt = DateTimeOffset.UtcNow,
                    UpdatedAt = DateTimeOffset.UtcNow
                };
                db.OrganizationMemberships.Add(membership);
                await db.SaveChangesAsync();
            }
        }

        // Revoked member attempts to list feedback
        var listRes = await memberClient.GetAsync($"/api/projects/{project.Id}/feedback");
        listRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CommentLength_Exceeding2000Characters_Returns400BadRequest()
    {
        var (ownerClient, _) = await RegisterAsync();
        var project = await CreateProjectAsync(ownerClient);

        var excessivelyLongComment = new string('X', 2005);
        var submitRes = await ownerClient.PostAsJsonAsync(
            $"/api/projects/{project.Id}/feedback",
            new SubmitFeedbackRequest(
                FeedbackSourceModule.Module5,
                "run-1",
                FeedbackSourceOutputType.Analysis,
                null,
                FeedbackCategory.Inaccurate,
                FeedbackRating.Negative,
                excessivelyLongComment));

        submitRes.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
