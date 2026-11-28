using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Urbanova.Domain;
using Urbanova.Domain.Entities;

namespace Urbanova.Infrastructure.Persistence.Configurations;

public sealed class OrganizationMembershipConfiguration : IEntityTypeConfiguration<OrganizationMembership>
{
    public void Configure(EntityTypeBuilder<OrganizationMembership> b)
    {
        b.ToTable("OrganizationMemberships");
        b.HasKey(x => x.Id);
        b.Property(x => x.Role).HasConversion<int>().IsRequired();
        b.Property(x => x.Status).HasConversion<int>().IsRequired().HasDefaultValue(MembershipStatus.Active);
        b.HasIndex(x => x.UserId);
        b.HasIndex(x => new { x.CompanyId, x.Status });
        b.HasIndex(x => new { x.CompanyId, x.UserId }).IsUnique();
        b.HasOne(x => x.Company).WithMany(x => x.Memberships)
            .HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.User).WithMany(x => x.OrganizationMemberships)
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class ProjectMembershipConfiguration : IEntityTypeConfiguration<ProjectMembership>
{
    public void Configure(EntityTypeBuilder<ProjectMembership> b)
    {
        b.ToTable("ProjectMemberships");
        b.HasKey(x => x.Id);
        b.Property(x => x.Role).HasConversion<int>().IsRequired();
        b.HasIndex(x => x.UserId);
        b.HasIndex(x => new { x.ProjectId, x.UserId }).IsUnique();
        b.HasOne(x => x.Project).WithMany(x => x.Memberships)
            .HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.User).WithMany(x => x.ProjectMemberships)
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class OrganizationInvitationConfiguration : IEntityTypeConfiguration<OrganizationInvitation>
{
    public void Configure(EntityTypeBuilder<OrganizationInvitation> b)
    {
        b.ToTable("OrganizationInvitations");
        b.HasKey(x => x.Id);
        b.Property(x => x.InviteeEmail).IsRequired().HasMaxLength(256);
        b.Property(x => x.TokenHash).IsRequired().HasMaxLength(64).IsFixedLength();
        b.Property(x => x.Role).HasConversion<int>().IsRequired();
        b.Property(x => x.Status).HasConversion<int>().IsRequired();
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasIndex(x => new { x.CompanyId, x.InviteeEmail });
        b.HasOne(x => x.Company).WithMany(x => x.Invitations)
            .HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class OwnershipTransferConfiguration : IEntityTypeConfiguration<OwnershipTransfer>
{
    public void Configure(EntityTypeBuilder<OwnershipTransfer> b)
    {
        b.ToTable("OwnershipTransfers");
        b.HasKey(x => x.Id);
        b.Property(x => x.Status).HasConversion<int>().IsRequired();
        b.HasIndex(x => x.ToOwnerId);
        b.HasIndex(x => new { x.CompanyId, x.Status });
        b.HasOne(x => x.Company).WithMany(x => x.OwnershipTransfers)
            .HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> b)
    {
        b.ToTable("AuditLogs");
        b.HasKey(x => x.Id);
        b.Property(x => x.Action).IsRequired().HasMaxLength(100);
        b.Property(x => x.TargetType).IsRequired().HasMaxLength(100);
        b.Property(x => x.Outcome).IsRequired().HasMaxLength(50).HasDefaultValue("Success");
        b.Property(x => x.MetadataJson).HasColumnType("nvarchar(max)");
        b.Property(x => x.TraceId).HasMaxLength(100);
        b.Property(x => x.IpAddress).HasMaxLength(50);
        b.HasIndex(x => new { x.CompanyId, x.CreatedAt });
        b.HasIndex(x => new { x.ActorId, x.CreatedAt });
    }
}
