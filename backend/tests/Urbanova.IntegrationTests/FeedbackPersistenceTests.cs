using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Application.Auth;
using Urbanova.Domain;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Persistence;
using Xunit;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Round 2: Module 10 Database Integration Tests.
/// Verifies schema generation, migrations, entity persistence, optimistic concurrency tokens,
/// unique idempotency indexes, and foreign key constraint behaviors against real SQL Server LocalDB.
/// </summary>
[Collection(IntegrationDbCollection.Name)]
public sealed class FeedbackPersistenceTests : IntegrationDbTestBase
{
    public FeedbackPersistenceTests(IntegrationDbFixture fixture) : base(fixture)
    {
    }

    private AppDbContext CreateDbContext()
    {
        var scope = Factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<AppDbContext>();
    }

    private async Task<(User User, Project Project, Company Company)> SeedTenantAsync(AppDbContext db)
    {
        var now = DateTimeOffset.UtcNow;
        var company = new Company
        {
            Id = Guid.NewGuid(),
            Name = "Feedback Test Org",
            Status = OrganizationStatus.Active,
            SubscriptionPlan = SubscriptionPlan.Enterprise,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Companies.Add(company);

        var domainUser = new User
        {
            Id = Guid.NewGuid(),
            Email = $"feedback-tester-{Guid.NewGuid():N}@urbanova.local",
            DisplayName = "Feedback Tester",
            Status = AccountStatus.Active,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.DomainUsers.Add(domainUser);

        var identityUser = new UrbanovaIdentityUser
        {
            Id = domainUser.Id,
            UserName = domainUser.Email,
            Email = domainUser.Email,
            DisplayName = domainUser.DisplayName,
            Status = AccountStatus.Active,
            CreatedAt = now
        };
        db.Users.Add(identityUser);

        var project = new Project
        {
            Id = Guid.NewGuid(),
            Name = "Urban Green District",
            OwnerId = domainUser.Id,
            CompanyId = company.Id,
            Status = ProjectStatus.Draft,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Projects.Add(project);

        await db.SaveChangesAsync();
        return (domainUser, project, company);
    }

    [Fact]
    public async Task SchemaVerification_FeedbackTablesAndColumns_MustExistInDatabase()
    {
        await using var db = CreateDbContext();

        // 1. Verify FeedbackRecords table can be queried
        var count = await db.FeedbackRecords.CountAsync();
        count.Should().BeGreaterThanOrEqualTo(0);

        // 2. Verify FeedbackReviewHistories table can be queried
        var historyCount = await db.FeedbackReviewHistories.CountAsync();
        historyCount.Should().BeGreaterThanOrEqualTo(0);
    }

    [Fact]
    public async Task FeedbackRecord_CanPersistAndRetrieveRoundTrip()
    {
        await using var db = CreateDbContext();
        var (user, project, company) = await SeedTenantAsync(db);

        var now = DateTimeOffset.UtcNow;
        var feedback = new FeedbackRecord
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            ProjectId = project.Id,
            CompanyId = company.Id,
            SourceModule = FeedbackSourceModule.Module5,
            SourceOutputId = "run-uuid-12345",
            SourceOutputType = FeedbackSourceOutputType.Analysis,
            SourceVersion = "0.1.0-mvp",
            Category = FeedbackCategory.Inaccurate,
            Rating = FeedbackRating.Negative,
            Comment = "Land surface temperature is too high for shaded polygon.",
            Status = FeedbackStatus.New,
            IdempotencyKey = "key-001",
            CreatedAt = now,
            UpdatedAt = now,
            CreatedBy = user.Id
        };

        db.FeedbackRecords.Add(feedback);
        await db.SaveChangesAsync();

        // Query back in fresh context
        await using var queryDb = CreateDbContext();
        var loaded = await queryDb.FeedbackRecords
            .Include(f => f.Project)
            .Include(f => f.Company)
            .Include(f => f.User)
            .FirstOrDefaultAsync(f => f.Id == feedback.Id);

        loaded.Should().NotBeNull();
        loaded!.UserId.Should().Be(user.Id);
        loaded.ProjectId.Should().Be(project.Id);
        loaded.CompanyId.Should().Be(company.Id);
        loaded.SourceModule.Should().Be(FeedbackSourceModule.Module5);
        loaded.SourceOutputId.Should().Be("run-uuid-12345");
        loaded.SourceOutputType.Should().Be(FeedbackSourceOutputType.Analysis);
        loaded.SourceVersion.Should().Be("0.1.0-mvp");
        loaded.Category.Should().Be(FeedbackCategory.Inaccurate);
        loaded.Rating.Should().Be(FeedbackRating.Negative);
        loaded.Comment.Should().Be("Land surface temperature is too high for shaded polygon.");
        loaded.Status.Should().Be(FeedbackStatus.New);
        loaded.IdempotencyKey.Should().Be("key-001");
        loaded.RowVersion.Should().NotBeNull();
    }

    [Fact]
    public async Task FeedbackReviewHistory_AppendsAuditEntriesChronologically()
    {
        await using var db = CreateDbContext();
        var (user, project, company) = await SeedTenantAsync(db);

        var feedback = new FeedbackRecord
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            ProjectId = project.Id,
            CompanyId = company.Id,
            SourceModule = FeedbackSourceModule.Module7,
            SourceOutputId = "rec-uuid-999",
            SourceOutputType = FeedbackSourceOutputType.Recommendation,
            Category = FeedbackCategory.Helpful,
            Rating = FeedbackRating.Positive,
            Comment = "Great green buffer suggestion.",
            Status = FeedbackStatus.New
        };

        db.FeedbackRecords.Add(feedback);
        await db.SaveChangesAsync();

        // 1. Transition: New -> UnderReview
        var history1 = new FeedbackReviewHistory
        {
            Id = Guid.NewGuid(),
            FeedbackRecordId = feedback.Id,
            PreviousStatus = FeedbackStatus.New,
            NewStatus = FeedbackStatus.UnderReview,
            ReviewerId = user.Id,
            ReviewReason = "Investigating recommendation accuracy"
        };
        db.FeedbackReviewHistories.Add(history1);
        feedback.Status = FeedbackStatus.UnderReview;
        feedback.ReviewedBy = user.Id;
        feedback.ReviewedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();

        // 2. Transition: UnderReview -> Resolved
        var history2 = new FeedbackReviewHistory
        {
            Id = Guid.NewGuid(),
            FeedbackRecordId = feedback.Id,
            PreviousStatus = FeedbackStatus.UnderReview,
            NewStatus = FeedbackStatus.Resolved,
            ReviewerId = user.Id,
            ReviewOutcome = FeedbackReviewOutcome.ConfirmedProductIssue,
            ReviewReason = "Confirmed recommendation is verified by urban planning guidelines"
        };
        db.FeedbackReviewHistories.Add(history2);
        feedback.Status = FeedbackStatus.Resolved;
        feedback.ReviewOutcome = FeedbackReviewOutcome.ConfirmedProductIssue;
        feedback.ReviewReason = history2.ReviewReason;
        feedback.ReviewedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();

        // Query back and inspect histories
        await using var queryDb = CreateDbContext();
        var loaded = await queryDb.FeedbackRecords
            .Include(f => f.ReviewHistories)
            .FirstOrDefaultAsync(f => f.Id == feedback.Id);

        loaded.Should().NotBeNull();
        loaded!.Status.Should().Be(FeedbackStatus.Resolved);
        loaded.ReviewOutcome.Should().Be(FeedbackReviewOutcome.ConfirmedProductIssue);
        loaded.ReviewHistories.Should().HaveCount(2);

        var sortedHistories = loaded.ReviewHistories.OrderBy(h => h.CreatedAt).ToList();
        sortedHistories[0].PreviousStatus.Should().Be(FeedbackStatus.New);
        sortedHistories[0].NewStatus.Should().Be(FeedbackStatus.UnderReview);
        sortedHistories[1].PreviousStatus.Should().Be(FeedbackStatus.UnderReview);
        sortedHistories[1].NewStatus.Should().Be(FeedbackStatus.Resolved);
        sortedHistories[1].ReviewOutcome.Should().Be(FeedbackReviewOutcome.ConfirmedProductIssue);
    }

    [Fact]
    public async Task IdempotencyKey_UniqueConstraint_PreventsDuplicateKeyPerUserAndProject()
    {
        await using var db = CreateDbContext();
        var (user, project, company) = await SeedTenantAsync(db);

        var feedback1 = new FeedbackRecord
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            ProjectId = project.Id,
            CompanyId = company.Id,
            SourceModule = FeedbackSourceModule.Module8,
            SourceOutputId = "rep-1",
            SourceOutputType = FeedbackSourceOutputType.Report,
            Category = FeedbackCategory.Helpful,
            Rating = FeedbackRating.Positive,
            IdempotencyKey = "unique-client-key-123"
        };
        db.FeedbackRecords.Add(feedback1);
        await db.SaveChangesAsync();

        var feedback2 = new FeedbackRecord
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            ProjectId = project.Id,
            CompanyId = company.Id,
            SourceModule = FeedbackSourceModule.Module8,
            SourceOutputId = "rep-1",
            SourceOutputType = FeedbackSourceOutputType.Report,
            Category = FeedbackCategory.Helpful,
            Rating = FeedbackRating.Positive,
            IdempotencyKey = "unique-client-key-123" // Same key!
        };
        db.FeedbackRecords.Add(feedback2);

        var act = async () => await db.SaveChangesAsync();
        await act.Should().ThrowAsync<DbUpdateException>("Duplicate idempotency key per (UserId, ProjectId) is prohibited by unique index.");
    }

    [Fact]
    public async Task OptimisticConcurrency_ConflictingUpdates_ShouldThrowDbUpdateConcurrencyException()
    {
        await using var db1 = CreateDbContext();
        var (user, project, company) = await SeedTenantAsync(db1);

        var feedback = new FeedbackRecord
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            ProjectId = project.Id,
            CompanyId = company.Id,
            SourceModule = FeedbackSourceModule.Module5,
            SourceOutputId = "run-conc-test",
            SourceOutputType = FeedbackSourceOutputType.Analysis,
            Category = FeedbackCategory.Inaccurate,
            Rating = FeedbackRating.Negative,
            Status = FeedbackStatus.New
        };
        db1.FeedbackRecords.Add(feedback);
        await db1.SaveChangesAsync();

        // Load same record in two distinct DbContext instances
        await using var contextA = CreateDbContext();
        await using var contextB = CreateDbContext();

        var entityA = await contextA.FeedbackRecords.FindAsync(feedback.Id);
        var entityB = await contextB.FeedbackRecords.FindAsync(feedback.Id);

        entityA.Should().NotBeNull();
        entityB.Should().NotBeNull();

        // Reviewer A updates status to UnderReview and saves
        entityA!.Status = FeedbackStatus.UnderReview;
        await contextA.SaveChangesAsync();

        // Reviewer B attempts to update the stale entity to Rejected
        entityB!.Status = FeedbackStatus.Rejected;
        entityB.ReviewReason = "Stale update attempt";

        var act = async () => await contextB.SaveChangesAsync();
        await act.Should().ThrowAsync<DbUpdateConcurrencyException>();
    }

    [Fact]
    public async Task NonCascadingDeleteConstraint_DeletingReferencedUserOrProject_MustBeBlocked()
    {
        await using var db = CreateDbContext();
        var (user, project, company) = await SeedTenantAsync(db);

        var feedback = new FeedbackRecord
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            ProjectId = project.Id,
            CompanyId = company.Id,
            SourceModule = FeedbackSourceModule.Module9,
            SourceOutputId = "exp-123",
            SourceOutputType = FeedbackSourceOutputType.Explanation,
            Category = FeedbackCategory.Helpful,
            Rating = FeedbackRating.Positive
        };
        db.FeedbackRecords.Add(feedback);
        await db.SaveChangesAsync();

        // Attempt to delete User who has feedback records in a fresh context (so SQL Server FK fires)
        await using var deleteDb = CreateDbContext();
        var userToDelete = new User { Id = user.Id };
        deleteDb.DomainUsers.Attach(userToDelete);
        deleteDb.DomainUsers.Remove(userToDelete);
        var deleteUserAct = async () => await deleteDb.SaveChangesAsync();
        await deleteUserAct.Should().ThrowAsync<DbUpdateException>("Feedback records restrict user deletion (foreign key restriction).");
    }
}
