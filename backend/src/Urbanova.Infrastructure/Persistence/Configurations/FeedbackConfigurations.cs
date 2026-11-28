using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Urbanova.Domain.Entities;

namespace Urbanova.Infrastructure.Persistence.Configurations;

public sealed class FeedbackRecordConfiguration : IEntityTypeConfiguration<FeedbackRecord>
{
    public void Configure(EntityTypeBuilder<FeedbackRecord> b)
    {
        b.ToTable("FeedbackRecords");
        b.HasKey(x => x.Id);

        b.Property(x => x.SourceModule).HasConversion<int>().IsRequired();
        b.Property(x => x.SourceOutputId).IsRequired().HasMaxLength(100);
        b.Property(x => x.SourceOutputType).HasConversion<int>().IsRequired();
        b.Property(x => x.SourceVersion).HasMaxLength(100);

        b.Property(x => x.Category).HasConversion<int>().IsRequired();
        b.Property(x => x.Rating).HasConversion<int>().IsRequired();
        b.Property(x => x.Comment).HasMaxLength(2000);

        b.Property(x => x.Status).HasConversion<int>().IsRequired();
        b.Property(x => x.Priority).HasConversion<int>();
        b.Property(x => x.ReviewOutcome).HasConversion<int>();
        b.Property(x => x.ReviewReason).HasMaxLength(2000);

        b.Property(x => x.IsApprovedForEvaluation).IsRequired().HasDefaultValue(false);
        b.Property(x => x.EvaluationNotes).HasMaxLength(2000);

        b.Property(x => x.IdempotencyKey).HasMaxLength(100);
        b.Property(x => x.IsOutdatedOutput).IsRequired().HasDefaultValue(false);
        b.Property(x => x.IsSourceUnavailable).IsRequired().HasDefaultValue(false);

        b.Property(x => x.RowVersion).IsRowVersion();

        // Query performance indexes
        b.HasIndex(x => x.ProjectId);
        b.HasIndex(x => new { x.ProjectId, x.CreatedAt });
        b.HasIndex(x => new { x.CompanyId, x.Status });
        b.HasIndex(x => new { x.SourceModule, x.SourceOutputId });
        b.HasIndex(x => new { x.Status, x.Category });
        
        // Idempotency unique index per project
        b.HasIndex(x => new { x.ProjectId, x.IdempotencyKey })
            .IsUnique()
            .HasFilter("[IdempotencyKey] IS NOT NULL");

        // Relationships: Restrict delete on project/user/company to prevent accidental data loss
        b.HasOne(x => x.Project).WithMany()
            .HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);

        b.HasOne(x => x.User).WithMany()
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);

        b.HasOne(x => x.Company).WithMany()
            .HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);

        b.HasMany(x => x.ReviewHistories).WithOne(x => x.FeedbackRecord)
            .HasForeignKey(x => x.FeedbackRecordId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class FeedbackReviewHistoryConfiguration : IEntityTypeConfiguration<FeedbackReviewHistory>
{
    public void Configure(EntityTypeBuilder<FeedbackReviewHistory> b)
    {
        b.ToTable("FeedbackReviewHistories");
        b.HasKey(x => x.Id);

        b.Property(x => x.PreviousStatus).HasConversion<int>().IsRequired();
        b.Property(x => x.NewStatus).HasConversion<int>().IsRequired();
        b.Property(x => x.ReviewOutcome).HasConversion<int>();
        b.Property(x => x.ReviewReason).HasMaxLength(2000);

        b.HasIndex(x => x.FeedbackRecordId);
        b.HasIndex(x => new { x.FeedbackRecordId, x.CreatedAt });
    }
}
