using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Urbanova.Domain;
using Urbanova.Domain.Entities;

namespace Urbanova.Infrastructure.Persistence.Configurations;

/// <summary>
/// M4-FND-01 provider-neutral environmental data foundation. All nullable metadata columns
/// stay nullable so missing source metadata is persisted as unknown rather than defaulted
/// (Module 4 BR 03/BR 10). No provider or dataset rows are seeded.
/// </summary>
public sealed class EnvironmentalDataProviderConfiguration : IEntityTypeConfiguration<EnvironmentalDataProvider>
{
    public void Configure(EntityTypeBuilder<EnvironmentalDataProvider> b)
    {
        b.ToTable("EnvironmentalDataProviders");
        b.HasKey(x => x.Id);
        b.Property(x => x.Code).IsRequired().HasMaxLength(100);
        b.HasIndex(x => x.Code).IsUnique();
        b.Property(x => x.Name).IsRequired().HasMaxLength(200);
        b.Property(x => x.ProviderType).HasConversion<int>().IsRequired()
            .HasDefaultValue(EnvironmentalProviderType.Unknown);
        b.Property(x => x.Description).HasMaxLength(2000);
    }
}

public sealed class EnvironmentalDatasetConfiguration : IEntityTypeConfiguration<EnvironmentalDataset>
{
    public void Configure(EntityTypeBuilder<EnvironmentalDataset> b)
    {
        b.ToTable("EnvironmentalDatasets");
        b.HasKey(x => x.Id);

        b.Property(x => x.ProjectId).IsRequired();
        b.HasIndex(x => x.ProjectId);

        // Provenance must never be silently orphaned: a referenced provider cannot be deleted
        // while datasets point at it. Null ProviderId means "source not registered".
        b.HasOne(x => x.Provider).WithMany()
            .HasForeignKey(x => x.ProviderId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.ProviderId);

        b.Property(x => x.Name).IsRequired().HasMaxLength(200);
        b.Property(x => x.DatasetIdentifier).HasMaxLength(200);
        b.Property(x => x.Version).HasMaxLength(100);

        b.Property(x => x.AcquisitionMethod).HasConversion<int>().IsRequired()
            .HasDefaultValue(EnvironmentalAcquisitionMethod.Unknown);
        // Dataset-level classification is the classification declared for the dataset as a whole.
        // It is not a fallback for variables: EnvironmentalDatasetVariable.DataClassification is
        // authoritative for each variable and stays Unknown when the variable itself is unknown.
        b.Property(x => x.DataClassification).HasConversion<int>().IsRequired()
            .HasDefaultValue(EnvironmentalDataClassification.Unknown);

        b.Property(x => x.Crs).HasMaxLength(50);
        // Units are variable-level only (EnvironmentalDatasetVariable.OriginalUnit). A dataset may
        // mix units, so no dataset-level unit column exists to act as a misleading fallback.
        b.Property(x => x.SpatialResolutionUnit).HasMaxLength(50);
        b.Property(x => x.TemporalResolutionUnit).HasMaxLength(50);

        b.Property(x => x.License).HasMaxLength(500);
        b.Property(x => x.Attribution).HasMaxLength(1000);

        // Quality metadata is separate from readiness/validation and defaults to
        // "not assessed", never to a validated or ready state.
        b.Property(x => x.QualityStatus).HasConversion<int>().IsRequired()
            .HasDefaultValue(EnvironmentalQualityStatus.NotAssessed);
        b.Property(x => x.QualityLimitations).HasMaxLength(2000);

        b.Property(x => x.SourceReference).HasMaxLength(500);
        b.Property(x => x.ProcessingNotes).HasMaxLength(2000);
        b.Property(x => x.Limitations).HasMaxLength(2000);

        // Project -> datasets does not cascade: project deletion must remove children
        // explicitly, matching every other project-owned aggregate (PRD §19).
        b.HasOne(x => x.Project).WithMany()
            .HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);

        b.HasMany(x => x.Variables).WithOne(x => x.Dataset)
            .HasForeignKey(x => x.DatasetId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class EnvironmentalDatasetVariableConfiguration : IEntityTypeConfiguration<EnvironmentalDatasetVariable>
{
    public void Configure(EntityTypeBuilder<EnvironmentalDatasetVariable> b)
    {
        b.ToTable("EnvironmentalDatasetVariables");
        b.HasKey(x => x.Id);
        b.Property(x => x.DatasetId).IsRequired();
        b.Property(x => x.Code).IsRequired().HasMaxLength(100);
        // A variable code is unique within its dataset; the same code may recur across datasets.
        b.HasIndex(x => new { x.DatasetId, x.Code }).IsUnique();
        b.Property(x => x.Description).HasMaxLength(2000);
        b.Property(x => x.OriginalUnit).HasMaxLength(100);
        // Variable-level classification is authoritative for this variable; it is never populated
        // from the dataset-level classification.
        b.Property(x => x.DataClassification).HasConversion<int>().IsRequired()
            .HasDefaultValue(EnvironmentalDataClassification.Unknown);
    }
}
