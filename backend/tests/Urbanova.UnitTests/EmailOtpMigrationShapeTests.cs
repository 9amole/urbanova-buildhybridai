using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Persistence;
using Urbanova.Infrastructure.Persistence.Migrations;

namespace Urbanova.UnitTests;

/// <summary>
/// PR2 migration guard: <c>AddEmailOtpChallenges</c> adds exactly one new table plus its two
/// indexes, drops only that table on the way down, and maps a filtered active-unique index
/// that is not time-dependent.
/// </summary>
public sealed class EmailOtpMigrationShapeTests
{
    [Fact]
    public void AddEmailOtpChallenges_ShouldCreateOnlyTheNewTableAndIndexes()
    {
        var migration = new AddEmailOtpChallenges();

        var table = migration.UpOperations.OfType<CreateTableOperation>().Should().ContainSingle().Subject;
        table.Name.Should().Be("EmailOtpChallenges");
        table.Columns.Select(column => column.Name).Should().BeEquivalentTo(
            "Id", "UserId", "CodeHash", "ExpiresAt", "AttemptCount", "ConsumedAt",
            "InvalidatedAt", "CreatedAt", "UpdatedAt", "CreatedBy", "RowVersion");

        table.Columns.Single(column => column.Name == "CodeHash").ColumnType
            .Should().Be("nchar(64)");
        table.Columns.Single(column => column.Name == "AttemptCount").DefaultValue
            .Should().Be(0);
        table.Columns.Single(column => column.Name == "RowVersion").IsRowVersion
            .Should().BeTrue();

        migration.UpOperations.OfType<CreateIndexOperation>().Should().HaveCount(2);
        var operationTypes = migration.UpOperations.Select(operation => operation.GetType()).ToArray();
        operationTypes.Should().OnlyContain(type =>
                type == typeof(CreateTableOperation) || type == typeof(CreateIndexOperation),
            "the migration must not alter unrelated tables");
        migration.UpOperations.OfType<AddForeignKeyOperation>().Should().BeEmpty();

        migration.DownOperations.Should().ContainSingle();
        migration.DownOperations[0].Should().BeOfType<DropTableOperation>()
            .Which.Name.Should().Be("EmailOtpChallenges");
    }

    [Fact]
    public void Model_ShouldMapActiveUniquenessAndRecentIssuanceIndexes()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(
                "Server=(localdb)\\MSSQLLocalDB;Database=Urbanova_ModelOnly;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        using var db = new AppDbContext(options);
        var entity = db.Model.FindEntityType(typeof(EmailOtpChallenge));
        entity.Should().NotBeNull();
        entity!.GetTableName().Should().Be("EmailOtpChallenges");

        var userId = entity.FindProperty(nameof(EmailOtpChallenge.UserId))!;
        var createdAt = entity.FindProperty(nameof(EmailOtpChallenge.CreatedAt))!;
        var expectedRecentIndex = new[] { userId.Name, createdAt.Name };

        var active = entity.GetIndexes()
            .Single(index => index.IsUnique && index.Properties.Count == 1 && index.Properties[0] == userId);
        active.GetFilter().Should().Be("[ConsumedAt] IS NULL AND [InvalidatedAt] IS NULL",
            "active uniqueness must not depend on the clock");

        entity.GetIndexes().Should().Contain(index =>
            index.Properties.Select(property => property.Name).SequenceEqual(expectedRecentIndex),
            "recent-issuance and UserId lookups share the composite index");

        var codeHash = entity.FindProperty(nameof(EmailOtpChallenge.CodeHash))!;
        codeHash.GetMaxLength().Should().Be(64);
        codeHash.IsFixedLength().Should().BeTrue();
        codeHash.IsNullable.Should().BeFalse();

        entity.FindProperty(nameof(EmailOtpChallenge.AttemptCount))!.GetDefaultValue()
            .Should().Be(0);
        entity.FindProperty(nameof(EmailOtpChallenge.RowVersion))!.IsConcurrencyToken
            .Should().BeTrue();
    }
}
