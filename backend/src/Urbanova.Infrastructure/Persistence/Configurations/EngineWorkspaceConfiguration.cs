using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Urbanova.Domain.Entities;

namespace Urbanova.Infrastructure.Persistence.Configurations;

/// <summary>One engine workspace per project; deleted with the project (it is that project's own state, like Site).</summary>
public sealed class EngineWorkspaceConfiguration : IEntityTypeConfiguration<EngineWorkspace>
{
    public void Configure(EntityTypeBuilder<EngineWorkspace> b)
    {
        b.ToTable("EngineWorkspaces");
        b.HasKey(x => x.Id);
        b.HasIndex(x => x.ProjectId).IsUnique();
        b.HasOne(x => x.Project).WithOne()
            .HasForeignKey<EngineWorkspace>(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
        b.Property(x => x.DesignsJson).HasColumnType("nvarchar(max)");
        b.Property(x => x.RulesJson).HasColumnType("nvarchar(max)");
        b.Property(x => x.RulesExtractionJson).HasColumnType("nvarchar(max)");
        b.Property(x => x.LastRunJson).HasColumnType("nvarchar(max)");
        b.Property(x => x.ReportsJson).HasColumnType("nvarchar(max)");
    }
}
