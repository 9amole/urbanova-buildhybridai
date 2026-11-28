using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Persistence;
using Urbanova.Infrastructure.Persistence.Migrations;

namespace Urbanova.UnitTests;

/// <summary>
/// PR #1 migration guard: <c>AddUserLinkedInProfile</c> must add exactly one nullable
/// <c>nvarchar(500)</c> column, drop exactly that column on the way down, and the mapped
/// model must carry no index or uniqueness for it.
/// </summary>
public sealed class AuthRegistrationProfileMigrationTests
{
    [Fact]
    public void AddUserLinkedInProfile_ShouldAddExactlyOneNullableColumn()
    {
        var migration = new AddUserLinkedInProfile();

        migration.UpOperations.Should().ContainSingle(
            "the migration must add the LinkedIn profile column and nothing else");

        var add = migration.UpOperations[0].Should().BeOfType<AddColumnOperation>().Subject;
        add.Table.Should().Be("Users");
        add.Name.Should().Be("LinkedInUrl");
        add.ClrType.Should().Be<string>();
        add.ColumnType.Should().Be("nvarchar(500)");
        add.MaxLength.Should().Be(500);
        add.IsNullable.Should().BeTrue("existing rows carry no LinkedIn profile URL");
        add.DefaultValue.Should().BeNull("no default or backfill may be introduced");

        migration.DownOperations.Should().ContainSingle();
        var drop = migration.DownOperations[0].Should().BeOfType<DropColumnOperation>().Subject;
        drop.Table.Should().Be("Users");
        drop.Name.Should().Be("LinkedInUrl");
    }

    [Fact]
    public void UserModel_ShouldMapLinkedInUrlAsNullableNvarchar500WithoutIndex()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(
                "Server=(localdb)\\MSSQLLocalDB;Database=Urbanova_ModelOnly;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        using var db = new AppDbContext(options);
        var entity = db.Model.FindEntityType(typeof(User));
        entity.Should().NotBeNull();

        var property = entity!.FindProperty(nameof(User.LinkedInUrl));
        property.Should().NotBeNull();
        property!.IsNullable.Should().BeTrue();
        property.GetMaxLength().Should().Be(500);
        property.GetColumnType().Should().Be("nvarchar(500)");
        entity.GetIndexes().Should().NotContain(index => index.Properties.Contains(property),
            "the LinkedIn URL is not queried — no index or uniqueness may be added");
    }
}
