using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// PR #1 migration verification against real LocalDB: <c>AddUserLinkedInProfile</c> applies
/// on top of the existing chain on a fresh test database, the added column is exactly a
/// nullable <c>nvarchar(500)</c> with no default or index, no confirmation/password column
/// exists anywhere, and existing-style user rows stay valid.
/// </summary>
public sealed class RegistrationProfileMigrationTests : IAsyncLifetime
{
    private WebApplicationFactory<Program> _factory = null!;

    public async Task InitializeAsync()
    {
        _factory = TestApp.CreateFactory(TestApp.MigrationTestDatabase);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private AppDbContext NewDbContext() =>
        _factory.Services.CreateScope().ServiceProvider.GetRequiredService<AppDbContext>();

    [Fact]
    public async Task AddUserLinkedInProfile_ShouldApplyOnTopOfTheExistingChain()
    {
        await using var db = NewDbContext();
        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();

        applied.Should().NotBeEmpty();
        applied.Should().Contain(m => m.EndsWith("AddAnalysisJobLeaseFoundation"));
        applied.Should().Contain(m => m.EndsWith("AddUserSettings"));
        applied.Should().Contain(m => m.EndsWith("AddAnalysisJobSubmissionIdempotency"));
        applied.Should().Contain(m => m.EndsWith("AddPasswordResetTokens"));
        applied.Should().Contain(m => m.EndsWith("AddModule5AnalysisEngine"));
        applied.Should().Contain(m => m.EndsWith("AddModule10UserFeedbackAndLearning"),
            "the Module 10 User Feedback & Learning migration is part of the applied chain");
        applied.Should().Contain(m => m.EndsWith("AddModule4EnvironmentalDataFoundation"),
            "the Module 4 Environmental Data Foundation migration is part of the applied chain");
        Array.IndexOf(applied, applied.Single(m => m.EndsWith("AddModule4EnvironmentalDataFoundation")))
            .Should().BeGreaterThan(
                Array.IndexOf(applied, applied.Single(m => m.EndsWith("AddModule10UserFeedbackAndLearning"))),
                "the Module 4 migration follows Module 10 on a freshly migrated database");
        applied.Should().Contain(migration => migration.EndsWith("AddUserLinkedInProfile"),
            "the PR1 profile migration applied before the OTP migration");
        applied.Should().Contain(migration => migration.EndsWith("EmailVerification"),
            "the previous chain (including the email-verification migration) applied first");
    }

    [Fact]
    public async Task Users_LinkedInUrl_ShouldBeNullableNvarchar500_WithoutDefaultOrIndex()
    {
        await using var db = NewDbContext();

        var (dataType, maxLength, isNullable) = await ReadColumnAsync(db, "Users", "LinkedInUrl");
        dataType.Should().Be("nvarchar");
        maxLength.Should().Be(500);
        isNullable.Should().Be("YES", "existing rows carry no LinkedIn profile URL");

        (await CountColumnAsync(db, "ConfirmPassword")).Should().Be(0,
            "the write-only confirmation is never persisted");
        (await CountColumnsLikeAsync(db, "%LinkedIn%")).Should().Be(1,
            "LinkedInUrl is the only LinkedIn column");
        (await CountIndexesForColumnAsync(db, "Users", "LinkedInUrl")).Should().Be(0,
            "the LinkedIn URL is display data — no index may exist");
    }

    [Fact]
    public async Task AddUserLinkedInProfile_UpgradeFromPreviousMigration_PreservesExistingUserRows()
    {
        await using var db = NewDbContext();
        await db.Database.EnsureDeletedAsync();
        var migrator = db.Database.GetService<IMigrator>();

        // Stop at the immediately preceding migration so the pre-PR1 schema is real, not
        // simulated by the current model.
        await migrator.MigrateAsync("20261018194901_AddAsyncAnalysisJobPersistence");
        (await db.Database.GetAppliedMigrationsAsync())
            .Should().NotContain(migration => migration.EndsWith("AddUserLinkedInProfile"));

        var userId = Guid.NewGuid();
        var email = $"pre-upgrade-{Guid.NewGuid():N}@example.com";
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO Users (Id, Email, DisplayName, CreatedAt, UpdatedAt) " +
            "VALUES ({0}, {1}, {2}, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET())",
            userId, email, "Pre-PR1 User");

        (await ColumnExistsAsync(db, "Users", "LinkedInUrl")).Should().BeFalse(
            "the previous migration does not have the LinkedIn column yet");

        await migrator.MigrateAsync();

        var upgraded = await db.DomainUsers.AsNoTracking().SingleAsync(u => u.Id == userId);
        upgraded.Email.Should().Be(email);
        upgraded.DisplayName.Should().Be("Pre-PR1 User");
        upgraded.LinkedInUrl.Should().BeNull("the new column is nullable and has no backfill");

        (await ReadColumnAsync(db, "Users", "LinkedInUrl")).Should()
            .Be(("nvarchar", (int?)500, "YES"));
    }

    [Fact]
    public async Task ExistingStyleUserRow_ShouldStayValid_AndColumnAcceptsNullThenValue()
    {
        await using var db = NewDbContext();
        var legacy = new User
        {
            Id = Guid.NewGuid(),
            Email = $"pre-migration-{Guid.NewGuid():N}@example.com",
            DisplayName = "Pre-migration User",
            Role = "Engineer",
            LinkedInUrl = null,
        };
        db.DomainUsers.Add(legacy);
        await db.SaveChangesAsync();

        (await db.DomainUsers.SingleAsync(u => u.Id == legacy.Id)).LinkedInUrl.Should().BeNull();

        legacy.LinkedInUrl = "https://www.linkedin.com/in/legacy-user";
        await db.SaveChangesAsync();

        (await db.DomainUsers.AsNoTracking().SingleAsync(u => u.Id == legacy.Id))
            .LinkedInUrl.Should().Be("https://www.linkedin.com/in/legacy-user");
    }

    private static async Task<bool> ColumnExistsAsync(AppDbContext db, string table, string column)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS " +
            "WHERE TABLE_NAME = @table AND COLUMN_NAME = @column";
        AddParameter(command, "@table", table);
        AddParameter(command, "@column", column);
        return Convert.ToInt32(await command.ExecuteScalarAsync()) > 0;
    }

    private static async Task<(string DataType, int? MaxLength, string IsNullable)> ReadColumnAsync(
        AppDbContext db, string table, string column)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT DATA_TYPE, CHARACTER_MAXIMUM_LENGTH, IS_NULLABLE FROM INFORMATION_SCHEMA.COLUMNS " +
            "WHERE TABLE_NAME = @table AND COLUMN_NAME = @column";
        AddParameter(command, "@table", table);
        AddParameter(command, "@column", column);

        await using var reader = await command.ExecuteReaderAsync();
        (await reader.ReadAsync()).Should().BeTrue($"column {table}.{column} must exist");
        return (reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetInt32(1), reader.GetString(2));
    }

    private static async Task<int> CountColumnAsync(AppDbContext db, string column)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS WHERE COLUMN_NAME = @column";
        AddParameter(command, "@column", column);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task<int> CountColumnsLikeAsync(AppDbContext db, string pattern)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS WHERE COLUMN_NAME LIKE @pattern";
        AddParameter(command, "@pattern", pattern);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task<int> CountIndexesForColumnAsync(AppDbContext db, string table, string column)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT COUNT(*) FROM sys.indexes i " +
            "JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id " +
            "JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id " +
            "WHERE i.object_id = OBJECT_ID(@table) AND c.name = @column";
        AddParameter(command, "@table", table);
        AddParameter(command, "@column", column);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static void AddParameter(System.Data.Common.DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
