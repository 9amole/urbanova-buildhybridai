using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Urbanova.Domain.Entities;
using Urbanova.Domain.Interfaces;

namespace Urbanova.Infrastructure.Persistence;

/// <summary>
/// EF Core context: Identity tables + URBANOVA aggregates. Applies all
/// IEntityTypeConfiguration in this assembly (Configurations/).
/// Implements IUnitOfWork and stamps CreatedAt/UpdatedAt automatically.
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<UrbanovaIdentityUser, IdentityRole<Guid>, Guid>(options), IUnitOfWork
{
    public DbSet<User> DomainUsers => Set<User>();
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<OrganizationMembership> OrganizationMemberships => Set<OrganizationMembership>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectMembership> ProjectMemberships => Set<ProjectMembership>();
    public DbSet<OrganizationInvitation> OrganizationInvitations => Set<OrganizationInvitation>();
    public DbSet<OwnershipTransfer> OwnershipTransfers => Set<OwnershipTransfer>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Site> Sites => Set<Site>();
    public DbSet<EngineeringFile> EngineeringFiles => Set<EngineeringFile>();
    public DbSet<AnalysisRun> AnalysisRuns => Set<AnalysisRun>();
    public DbSet<AnalysisResult> AnalysisResults => Set<AnalysisResult>();
    public DbSet<AnalysisJob> AnalysisJobs => Set<AnalysisJob>();
    public DbSet<AnalysisJobResult> AnalysisJobResults => Set<AnalysisJobResult>();
    public DbSet<Scenario> Scenarios => Set<Scenario>();
    public DbSet<Recommendation> Recommendations => Set<Recommendation>();
    public DbSet<CostEstimate> CostEstimates => Set<CostEstimate>();
    public DbSet<Report> Reports => Set<Report>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<EmailVerificationToken> EmailVerificationTokens => Set<EmailVerificationToken>();
    public DbSet<EmailOtpChallenge> EmailOtpChallenges => Set<EmailOtpChallenge>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<RecommendationRule> RecommendationRules => Set<RecommendationRule>();
    public DbSet<UserSettings> UserSettings => Set<UserSettings>();
    public DbSet<FeedbackRecord> FeedbackRecords => Set<FeedbackRecord>();
    public DbSet<FeedbackReviewHistory> FeedbackReviewHistories => Set<FeedbackReviewHistory>();
    public DbSet<EnvironmentalDataProvider> EnvironmentalDataProviders => Set<EnvironmentalDataProvider>();
    public DbSet<EnvironmentalDataset> EnvironmentalDatasets => Set<EnvironmentalDataset>();
    public DbSet<EnvironmentalDatasetVariable> EnvironmentalDatasetVariables => Set<EnvironmentalDatasetVariable>();
    public DbSet<EngineWorkspace> EngineWorkspaces => Set<EngineWorkspace>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }

    public override Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var e in ChangeTracker.Entries<Domain.Common.EntityBase>())
        {
            if (e.State == EntityState.Added)
            {
                e.Entity.CreatedAt = now;
                e.Entity.UpdatedAt = now;
            }
            else if (e.State == EntityState.Modified)
            {
                e.Entity.UpdatedAt = now;
            }
        }
        return base.SaveChangesAsync(ct);
    }

    async Task<int> IUnitOfWork.SaveChangesAsync(CancellationToken ct) => await SaveChangesAsync(ct);
}
