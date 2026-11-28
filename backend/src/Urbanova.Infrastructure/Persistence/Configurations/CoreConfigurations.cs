using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Urbanova.Domain;
using Urbanova.Domain.Entities;

namespace Urbanova.Infrastructure.Persistence.Configurations;

public sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> b)
    {
        b.ToTable("Users");
        b.HasKey(x => x.Id);
        b.Property(x => x.Email).IsRequired().HasMaxLength(256);
        b.HasIndex(x => x.Email).IsUnique();
        b.Property(x => x.DisplayName).HasMaxLength(200);
        // Profile role (job title) — NOT an Identity role; nullable for pre-multi-step users.
        b.Property(x => x.Role).HasMaxLength(50);
        // Optional LinkedIn personal-profile URL (canonical HTTPS form); no index, no uniqueness.
        b.Property(x => x.LinkedInUrl).HasMaxLength(500);
        // Optional employer link; deleting a company unlinks members, never deletes them.
        b.HasOne(x => x.Company).WithMany(x => x.Users)
            .HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.SetNull);
        b.Property(x => x.Status).HasConversion<int>().IsRequired().HasDefaultValue(AccountStatus.Active);
        b.Property(x => x.EmailVerifiedAt);
        b.Property(x => x.LastLoginAt);
        b.Property(x => x.IsPlatformAdmin).IsRequired().HasDefaultValue(false);
        b.HasMany(x => x.OrganizationMemberships).WithOne(x => x.User)
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.ProjectMemberships).WithOne(x => x.User)
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class CompanyConfiguration : IEntityTypeConfiguration<Company>
{
    public void Configure(EntityTypeBuilder<Company> b)
    {
        b.ToTable("Companies");
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).IsRequired().HasMaxLength(200);
        b.Property(x => x.Description).HasMaxLength(2000);
        // Registration profile fields — nullable: legacy rows and generic-CRUD companies
        // may carry no profile (required only in the multi-step registration flow).
        b.Property(x => x.CompanyType).HasMaxLength(50);
        b.Property(x => x.CompanySize).HasMaxLength(20);
        b.Property(x => x.Industry).HasMaxLength(100);
        b.Property(x => x.Country).HasMaxLength(100);
        b.Property(x => x.City).HasMaxLength(100);
        b.Property(x => x.Address).HasMaxLength(500);
        b.Property(x => x.Website).HasMaxLength(500);
        b.Property(x => x.OwnerId);
        b.Property(x => x.Status).HasConversion<int>().IsRequired().HasDefaultValue(OrganizationStatus.Active);
        b.Property(x => x.SubscriptionPlan).HasConversion<int>().IsRequired().HasDefaultValue(SubscriptionPlan.Business);
        b.HasIndex(x => x.Name);
        b.HasIndex(x => x.OwnerId);
        b.HasMany(x => x.Memberships).WithOne(x => x.Company)
            .HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Invitations).WithOne(x => x.Company)
            .HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.OwnershipTransfers).WithOne(x => x.Company)
            .HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Projects).WithOne(x => x.Company)
            .HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class ProjectConfiguration : IEntityTypeConfiguration<Project>
{
    public void Configure(EntityTypeBuilder<Project> b)
    {
        b.ToTable("Projects");
        b.HasKey(x => x.Id);
        b.Property(x => x.OwnerId).IsRequired();
        b.Property(x => x.Name).IsRequired().HasMaxLength(200);
        b.Property(x => x.Description).HasMaxLength(2000);
        b.Property(x => x.ProjectType).HasMaxLength(100);
        b.Property(x => x.AnalysisObjective).HasMaxLength(500);
        b.Property(x => x.ScientificProjectId).HasMaxLength(100);
        b.Property(x => x.Status).HasConversion<int>().IsRequired();
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasIndex(x => x.OwnerId);
        b.Property(x => x.CompanyId);
        b.HasIndex(x => x.CompanyId);
        b.HasIndex(x => new { x.OwnerId, x.Name });
        b.HasOne(x => x.Company).WithMany(x => x.Projects)
            .HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.SetNull);
        b.HasMany(x => x.Memberships).WithOne(x => x.Project)
            .HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);

        // SQL Server forbids multiple cascade paths (Project -> Runs + Project -> Scenarios
        // with cross-FKs between them), and PRD §19 requires failed ops to never destroy
        // project data. Only the 1:1 Site cascades; all other children use Restrict so
        // the application layer deletes explicitly in dependency order.
        b.HasOne(x => x.Site).WithOne(x => x.Project)
            .HasForeignKey<Site>(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Files).WithOne(x => x.Project)
            .HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Scenarios).WithOne(x => x.Project)
            .HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.AnalysisRuns).WithOne(x => x.Project)
            .HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.AnalysisJobs).WithOne(x => x.Project)
            .HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Recommendations).WithOne(x => x.Project)
            .HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.CostEstimates).WithOne(x => x.Project)
            .HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Reports).WithOne(x => x.Project)
            .HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class SiteConfiguration : IEntityTypeConfiguration<Site>
{
    public void Configure(EntityTypeBuilder<Site> b)
    {
        b.ToTable("Sites");
        b.HasKey(x => x.Id);
        b.HasIndex(x => x.ProjectId).IsUnique();
        b.Property(x => x.Address).HasMaxLength(500);
        b.Property(x => x.City).HasMaxLength(100);
        b.Property(x => x.Country).HasMaxLength(100);
        b.Property(x => x.BoundaryGeoJson).HasColumnType("nvarchar(max)");
        b.Property(x => x.Crs).IsRequired().HasMaxLength(50).HasDefaultValue("EPSG:4326");
    }
}

public sealed class EngineeringFileConfiguration : IEntityTypeConfiguration<EngineeringFile>
{
    public void Configure(EntityTypeBuilder<EngineeringFile> b)
    {
        b.ToTable("EngineeringFiles");
        b.HasKey(x => x.Id);
        b.Property(x => x.FileName).IsRequired().HasMaxLength(260);
        b.Property(x => x.ContentType).IsRequired().HasMaxLength(200);
        b.Property(x => x.StoragePath).IsRequired().HasMaxLength(1000);
        b.Property(x => x.FormatDetected).HasMaxLength(100);
        b.Property(x => x.HashSha256).IsRequired().HasMaxLength(64).IsFixedLength();
        b.Property(x => x.ValidationStatus).HasConversion<int>().IsRequired();
        b.Property(x => x.ValidationErrorsJson).HasColumnType("nvarchar(max)");
        b.Property(x => x.MetadataJson).HasColumnType("nvarchar(max)");
        // Dedupe: same content hash cannot repeat within one project.
        b.HasIndex(x => new { x.ProjectId, x.HashSha256 }).IsUnique();
        b.HasIndex(x => x.ProjectId);
    }
public sealed class UserSettingsConfiguration : IEntityTypeConfiguration<UserSettings>
{
    public void Configure(EntityTypeBuilder<UserSettings> b)
    {
        b.ToTable("UserSettings");
        b.HasKey(x => x.Id);
        b.Property(x => x.UserId).IsRequired();
        b.HasIndex(x => x.UserId).IsUnique();
        b.Property(x => x.PreferencesJson).HasMaxLength(4000);
        b.Property(x => x.NotificationsJson).HasMaxLength(4000);
        b.Property(x => x.ProfileJson).HasMaxLength(4000);
    }
}
}
