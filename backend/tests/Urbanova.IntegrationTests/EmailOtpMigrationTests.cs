using System.Data.Common;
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
/// PR2 migration verification against real LocalDB: the additive OTP migration applies on a
/// fresh database and on top of <c>AddUserLinkedInProfile</c>, preserves existing pending users
/// and link rows, creates only the expected table/indexes, and its Down removes only the OTP
/// table.
/// </summary>
public sealed class EmailOtpMigrationTests : IAsyncLifetime
{
    private const string PreviousMigration = "20261019190827_AddUserLinkedInProfile";
    private const string Module10Migration = "AddModule10UserFeedbackAndLearning";
    private const string Module4Migration = "AddModule4EnvironmentalDataFoundation";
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
    public async Task FreshDatabase_AppliesOtpMigrationBeforeTheLatestMigration()
    {
        await using var db = NewDbContext();
        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();

        applied.Should().NotBeEmpty();
        applied.Should().Contain(migration => migration.EndsWith("AddEmailOtpChallenges"));
        applied.Should().Contain(migration => migration.EndsWith("AddUserLinkedInProfile"));
        applied.Should().Contain(m => m.EndsWith("AddAnalysisJobLeaseFoundation"));
        applied.Should().Contain(m => m.EndsWith("AddUserSettings"));
        applied.Should().Contain(m => m.EndsWith("AddAnalysisJobSubmissionIdempotency"));
        applied.Should().Contain(m => m.EndsWith("AddPasswordResetTokens"));
        applied.Should().Contain(m => m.EndsWith(Module10Migration),
            "the OTP migration is followed by the Module 10 migration");
        applied.Should().Contain(m => m.EndsWith(Module4Migration),
            "the OTP migration is followed by the Module 4 migration");
        Array.IndexOf(applied, applied.Single(m => m.EndsWith(Module4Migration)))
            .Should().BeGreaterThan(
                Array.IndexOf(applied, applied.Single(m => m.EndsWith(Module10Migration))),
                "the Module 4 migration follows Module 10 in the applied chain");
    }

    [Fact]
    public async Task TableAndIndexes_HaveTheExpectedShape()
    {
        await using var db = NewDbContext();
        var columns = await ColumnsAsync(db, "EmailOtpChallenges");

        columns.Keys.Should().BeEquivalentTo(
            "Id", "UserId", "CodeHash", "ExpiresAt", "AttemptCount", "ConsumedAt",
            "InvalidatedAt", "CreatedAt", "UpdatedAt", "CreatedBy", "RowVersion");

        columns["CodeHash"].Should().Be(("nchar", (int?)64, "NO"));
        columns["ExpiresAt"].Should().Be(("datetimeoffset", (int?)null, "NO"));
        columns["AttemptCount"].Should().Be(("int", (int?)null, "NO"));
        columns["ConsumedAt"].Should().Be(("datetimeoffset", (int?)null, "YES"));
        columns["InvalidatedAt"].Should().Be(("datetimeoffset", (int?)null, "YES"));
        columns["CreatedBy"].Should().Be(("uniqueidentifier", (int?)null, "YES"));

        var indexes = await IndexesAsync(db, "EmailOtpChallenges");
        var active = indexes.Single(index => index.Name == "UX_EmailOtpChallenges_UserId_Active");
        active.IsUnique.Should().BeTrue();
        active.Filter.Should().NotBeNull().And.Contain("ConsumedAt")
            .And.Contain("InvalidatedAt").And.Contain("IS NULL");

        var recent = indexes.Single(index => index.Name == "IX_EmailOtpChallenges_UserId_CreatedAt");
        recent.IsUnique.Should().BeFalse();
        (await IndexColumnsAsync(db, "EmailOtpChallenges", recent.Name))
            .Should().Equal("UserId", "CreatedAt");

        var defaultDefinition = await ColumnDefaultAsync(db, "EmailOtpChallenges", "AttemptCount");
        defaultDefinition.Should().NotBeNull().And.Contain("0");
    }

    [Fact]
    public async Task UpgradeFromAddUserLinkedInProfile_PreservesPendingUserAndLinkRow()
    {
        await using var db = NewDbContext();
        await db.Database.EnsureDeletedAsync();
        var migrator = db.Database.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration);

        (await TableExistsAsync(db, "EmailOtpChallenges")).Should().BeFalse(
            "the previous migration predates the OTP table");

        var userId = Guid.NewGuid();
        var email = $"pending-{Guid.NewGuid():N}@example.com";
        var tokenHash = Convert.ToHexString(
            System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

        // The database is at the pre-OTP schema while the EF model also maps columns added by
        // later migrations (Users.Status, AspNetUsers.Status). Seed through raw SQL so the
        // insert touches only columns that exist at this migration.
        await LegacySchemaSeed.IdentityUserAsync(db, userId, email, displayName: "Pending User");
        await LegacySchemaSeed.DomainUserAsync(db, userId, email, displayName: "Pending User");
        await LegacySchemaSeed.EmailVerificationTokenAsync(db, userId, tokenHash);

        await migrator.MigrateAsync();

        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        applied.Should().Contain(m => m.EndsWith("AddAnalysisJobLeaseFoundation"));
        applied.Should().Contain(m => m.EndsWith("AddUserSettings"));
        applied.Should().Contain(m => m.EndsWith("AddAnalysisJobSubmissionIdempotency"));
        applied.Should().Contain(m => m.EndsWith(Module10Migration));
        applied.Should().Contain(m => m.EndsWith(Module4Migration));
        Array.IndexOf(applied, applied.Single(m => m.EndsWith(Module4Migration)))
            .Should().BeGreaterThan(
                Array.IndexOf(applied, applied.Single(m => m.EndsWith(Module10Migration))),
                "the upgraded database ends with Module 4 after Module 10");
        (await TableExistsAsync(db, "EmailOtpChallenges")).Should().BeTrue();

        var pending = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId);
        pending.Email.Should().Be(email);
        pending.RequiresEmailVerification.Should().BeTrue("the upgrade must not activate anyone");
        pending.EmailConfirmed.Should().BeFalse();

        var link = await db.EmailVerificationTokens.AsNoTracking().SingleAsync(t => t.UserId == userId);
        link.TokenHash.Should().Be(tokenHash);
        link.ConsumedAt.Should().BeNull("existing link tokens stay valid across the upgrade");
        (await db.EmailOtpChallenges.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Down_RemovesOnlyTheOtpTable_AndPreservesExistingRows()
    {
        await using var db = NewDbContext();
        await db.Database.EnsureDeletedAsync();

        var migrator = db.Database.GetService<IMigrator>();
        // Stop exactly at the OTP migration: rolling back to its predecessor then executes
        // only this migration's Down, which is what the test verifies.
        await migrator.MigrateAsync("20261020044232_AddEmailOtpChallenges");

        var userId = Guid.NewGuid();
        var email = $"down-{Guid.NewGuid():N}@example.com";
        var tokenHash = Convert.ToHexString(
            System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

        await LegacySchemaSeed.IdentityUserAsync(db, userId, email);
        await LegacySchemaSeed.DomainUserAsync(db, userId, email);
        await LegacySchemaSeed.EmailVerificationTokenAsync(db, userId, tokenHash);

        await migrator.MigrateAsync(PreviousMigration);

        (await TableExistsAsync(db, "EmailOtpChallenges")).Should().BeFalse(
            "Down removes the additive table and nothing else");

        // The target schema predates Users.Status/AspNetUsers.Status, so read the preserved
        // rows with raw SQL instead of the current EF model.
        (await db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS [Value] FROM AspNetUsers WHERE Id = {0} AND RequiresEmailVerification = 1",
            userId).SingleAsync()).Should().Be(1);
        (await db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS [Value] FROM EmailVerificationTokens " +
            "WHERE UserId = {0} AND TokenHash = {1} AND ConsumedAt IS NULL",
            userId, tokenHash).SingleAsync()).Should().Be(1);
        (await TableExistsAsync(db, "EmailVerificationTokens")).Should().BeTrue();
        (await TableExistsAsync(db, "Users")).Should().BeTrue();
    }

    private static async Task<Dictionary<string, (string DataType, int? MaxLength, string IsNullable)>>
        ColumnsAsync(AppDbContext db, string table)
    {
        var result = new Dictionary<string, (string, int?, string)>(StringComparer.Ordinal);
        var connection = await OpenAsync(db);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT COLUMN_NAME, DATA_TYPE, CHARACTER_MAXIMUM_LENGTH, IS_NULLABLE " +
            "FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = @table";
        AddParameter(command, "@table", table);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            result[reader.GetString(0)] = (
                reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetInt32(2),
                reader.GetString(3));
        }
        return result;
    }

    private static async Task<List<(string Name, bool IsUnique, string? Filter)>>
        IndexesAsync(AppDbContext db, string table)
    {
        var result = new List<(string, bool, string?)>();
        var connection = await OpenAsync(db);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT i.name, i.is_unique, i.filter_definition FROM sys.indexes i " +
            "WHERE i.object_id = OBJECT_ID(@table) AND i.name IS NOT NULL";
        AddParameter(command, "@table", table);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            result.Add((reader.GetString(0), reader.GetBoolean(1),
                reader.IsDBNull(2) ? null : reader.GetString(2)));
        }
        return result;
    }

    private static async Task<string[]> IndexColumnsAsync(
        AppDbContext db, string table, string index)
    {
        var result = new List<string>();
        var connection = await OpenAsync(db);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT c.name FROM sys.indexes i " +
            "JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id " +
            "JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id " +
            "WHERE i.object_id = OBJECT_ID(@table) AND i.name = @index ORDER BY ic.key_ordinal";
        AddParameter(command, "@table", table);
        AddParameter(command, "@index", index);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            result.Add(reader.GetString(0));
        return result.ToArray();
    }

    private static async Task<string?> ColumnDefaultAsync(
        AppDbContext db, string table, string column)
    {
        var connection = await OpenAsync(db);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT COLUMN_DEFAULT FROM INFORMATION_SCHEMA.COLUMNS " +
            "WHERE TABLE_NAME = @table AND COLUMN_NAME = @column";
        AddParameter(command, "@table", table);
        AddParameter(command, "@column", column);
        return await command.ExecuteScalarAsync() as string;
    }

    private static async Task<bool> TableExistsAsync(AppDbContext db, string table)
    {
        var connection = await OpenAsync(db);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT COUNT(*) FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_NAME = @table";
        AddParameter(command, "@table", table);
        return Convert.ToInt32(await command.ExecuteScalarAsync()) > 0;
    }

    private static async Task<DbConnection> OpenAsync(AppDbContext db)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync();
        return connection;
    }

    private static void AddParameter(DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
