using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Persistence;
using Urbanova.Infrastructure.Persistence.Migrations;

namespace Urbanova.UnitTests;

/// <summary>
/// PR3 migration guard: <c>AddPasswordResetTokens</c> is exactly one additive table + its three
/// indexes, drops only that table on the way down, and maps a filtered active-unique index that
/// does not depend on the clock.
/// </summary>
public sealed class PasswordResetMigrationShapeTests
{
    [Fact]
    public void AddPasswordResetTokens_ShouldCreateOnlyTheNewTableAndIndexes()
    {
        var migration = new AddPasswordResetTokens();

        var table = migration.UpOperations.OfType<CreateTableOperation>().Should().ContainSingle().Subject;
        table.Name.Should().Be("PasswordResetTokens");
        table.Columns.Select(column => column.Name).Should().BeEquivalentTo(
            "Id", "UserId", "TokenHash", "ExpiresAt", "ConsumedAt", "InvalidatedAt",
            "CreatedAt", "UpdatedAt", "CreatedBy", "RowVersion");

        table.Columns.Single(column => column.Name == "TokenHash").ColumnType
            .Should().Be("nchar(64)");
        table.Columns.Single(column => column.Name == "RowVersion").IsRowVersion
            .Should().BeTrue();

        migration.UpOperations.OfType<CreateIndexOperation>().Should().HaveCount(3);
        var operationTypes = migration.UpOperations.Select(operation => operation.GetType()).ToArray();
        operationTypes.Should().OnlyContain(type =>
                type == typeof(CreateTableOperation) || type == typeof(CreateIndexOperation),
            "the migration must not alter unrelated tables");
        migration.UpOperations.OfType<AddForeignKeyOperation>().Should().BeEmpty();

        var tokenHashIndex = migration.UpOperations.OfType<CreateIndexOperation>()
            .Single(index => index.Name == "IX_PasswordResetTokens_TokenHash");
        tokenHashIndex.IsUnique.Should().BeTrue();
        tokenHashIndex.Columns.Should().Equal("TokenHash");

        var activeIndex = migration.UpOperations.OfType<CreateIndexOperation>()
            .Single(index => index.Name == "UX_PasswordResetTokens_UserId_Active");
        activeIndex.IsUnique.Should().BeTrue();
        activeIndex.Columns.Should().Equal("UserId");
        activeIndex.Filter.Should().Be("[ConsumedAt] IS NULL AND [InvalidatedAt] IS NULL");

        migration.DownOperations.Should().ContainSingle();
        migration.DownOperations[0].Should().BeOfType<DropTableOperation>()
            .Which.Name.Should().Be("PasswordResetTokens");
    }

    [Fact]
    public void Model_ShouldMapHashAndActiveUniquenessWithoutATimeFilter()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(
                "Server=(localdb)\\MSSQLLocalDB;Database=Urbanova_ModelOnly;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        using var db = new AppDbContext(options);
        var entity = db.Model.FindEntityType(typeof(PasswordResetToken));
        entity.Should().NotBeNull();
        entity!.GetTableName().Should().Be("PasswordResetTokens");

        var userId = entity.FindProperty(nameof(PasswordResetToken.UserId))!;
        var createdAt = entity.FindProperty(nameof(PasswordResetToken.CreatedAt))!;
        var active = entity.GetIndexes()
            .Single(index => index.IsUnique && index.Properties.Count == 1 && index.Properties[0] == userId);
        active.GetFilter().Should().Be("[ConsumedAt] IS NULL AND [InvalidatedAt] IS NULL");
        active.GetDatabaseName().Should().Be("UX_PasswordResetTokens_UserId_Active");

        entity.GetIndexes().Should().Contain(index =>
            index.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { userId.Name, createdAt.Name }));

        var tokenHash = entity.FindProperty(nameof(PasswordResetToken.TokenHash))!;
        tokenHash.GetMaxLength().Should().Be(64);
        tokenHash.IsFixedLength().Should().BeTrue();
        tokenHash.IsNullable.Should().BeFalse();
        entity.GetIndexes().Should().Contain(index =>
            index.IsUnique && index.Properties.Count == 1
            && index.Properties[0].Name == nameof(PasswordResetToken.TokenHash));

        entity.FindProperty(nameof(PasswordResetToken.RowVersion))!.IsConcurrencyToken
            .Should().BeTrue();
    }
}
