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
/// PR3 migration verification against real LocalDB: the additive reset-token migration applies on
/// a fresh database and on top of <c>AddEmailOtpChallenges</c>, preserves existing users, link
/// and OTP rows, creates only the expected table/indexes, and its Down drops only that table.
/// </summary>
public sealed class PasswordResetMigrationTests : IAsyncLifetime
{
    private const string PreviousMigration = "20261020044232_AddEmailOtpChallenges";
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
    public async Task FreshDatabase_AppliesPasswordResetMigrationBeforeTheLatestMigration()
    {
        await using var db = NewDbContext();
        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();

        applied.Should().NotBeEmpty();
        applied.Should().Contain(m => m.EndsWith("AddAnalysisJobLeaseFoundation"));
        applied.Should().Contain(m => m.EndsWith("AddUserSettings"));
        applied.Should().Contain(m => m.EndsWith("AddAnalysisJobSubmissionIdempotency"));
        applied.Should().Contain(m => m.EndsWith("AddPasswordResetTokens"));
        applied.Should().Contain(m => m.EndsWith(Module10Migration),
            "the Module 10 migration is part of the applied chain");
        applied.Should().Contain(m => m.EndsWith(Module4Migration),
            "the Module 4 migration is part of the applied chain");
        Array.IndexOf(applied, applied.Single(m => m.EndsWith(Module4Migration)))
            .Should().BeGreaterThan(
                Array.IndexOf(applied, applied.Single(m => m.EndsWith(Module10Migration))),
                "the Module 4 migration follows Module 10 in the applied chain");
        applied.Should().Contain(migration => migration.EndsWith("AddEmailOtpChallenges"));
    }

    [Fact]
    public async Task TableAndIndexes_HaveTheExpectedShape()
    {
        await using var db = NewDbContext();
        var columns = await ColumnsAsync(db, "PasswordResetTokens");

        columns.Keys.Should().BeEquivalentTo(
            "Id", "UserId", "TokenHash", "ExpiresAt", "ConsumedAt", "InvalidatedAt",
            "CreatedAt", "UpdatedAt", "CreatedBy", "RowVersion");

        columns["TokenHash"].Should().Be(("nchar", (int?)64, "NO"));
        columns["UserId"].Should().Be(("uniqueidentifier", (int?)null, "NO"));
        columns["ExpiresAt"].Should().Be(("datetimeoffset", (int?)null, "NO"));
        columns["ConsumedAt"].Should().Be(("datetimeoffset", (int?)null, "YES"));
        columns["InvalidatedAt"].Should().Be(("datetimeoffset", (int?)null, "YES"));
        columns["CreatedBy"].Should().Be(("uniqueidentifier", (int?)null, "YES"));

        var indexes = await IndexesAsync(db, "PasswordResetTokens");
        var active = indexes.Single(index => index.Name == "UX_PasswordResetTokens_UserId_Active");
        active.IsUnique.Should().BeTrue();
        active.Filter.Should().NotBeNull().And.Contain("ConsumedAt")
            .And.Contain("InvalidatedAt").And.Contain("IS NULL");

        var byHash = indexes.Single(index => index.Name == "IX_PasswordResetTokens_TokenHash");
        byHash.IsUnique.Should().BeTrue();
        (await IndexColumnsAsync(db, "PasswordResetTokens", byHash.Name))
            .Should().Equal("TokenHash");

        var recent = indexes.Single(index => index.Name == "IX_PasswordResetTokens_UserId_CreatedAt");
        recent.IsUnique.Should().BeFalse();
        (await IndexColumnsAsync(db, "PasswordResetTokens", recent.Name))
            .Should().Equal("UserId", "CreatedAt");
    }

    [Fact]
    public async Task UpgradeFromEmailOtp_PreservesExistingUsersLinksAndChallenges()
    {
        await using var db = NewDbContext();
        await db.Database.EnsureDeletedAsync();
        var migrator = db.Database.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration);

        (await TableExistsAsync(db, "PasswordResetTokens")).Should().BeFalse(
            "the previous migration predates the reset-token table");

        var userId = Guid.NewGuid();
        var email = $"reset-upgrade-{Guid.NewGuid():N}@example.com";
        var linkHash = Hash();
        var otpHash = Hash();
        var refreshHash = Hash();

        // The database is at the pre-reset schema while the EF model also maps columns added
        // by later migrations (Users.Status, AspNetUsers.Status). Seed through raw SQL so the
        // inserts touch only columns that exist at this migration.
        await LegacySchemaSeed.IdentityUserAsync(
            db, userId, email, displayName: "Reset Upgrade User", lockoutEnabled: true);
        await LegacySchemaSeed.DomainUserAsync(db, userId, email, displayName: "Reset Upgrade User");
        await LegacySchemaSeed.EmailVerificationTokenAsync(db, userId, linkHash);
        await LegacySchemaSeed.EmailOtpChallengeAsync(db, userId, otpHash, attemptCount: 2);
        await LegacySchemaSeed.RefreshTokenAsync(db, userId, refreshHash);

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
        (await TableExistsAsync(db, "PasswordResetTokens")).Should().BeTrue();
        (await db.PasswordResetTokens.CountAsync()).Should().Be(0,
            "the migration must not synthesize recovery tokens");

        var pending = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId);
        pending.Email.Should().Be(email);
        pending.RequiresEmailVerification.Should().BeTrue("the upgrade must not activate anyone");
        pending.EmailConfirmed.Should().BeFalse();
        pending.LockoutEnabled.Should().BeTrue();

        (await db.EmailVerificationTokens.AsNoTracking().SingleAsync(t => t.UserId == userId))
            .TokenHash.Should().Be(linkHash);
        var challenge = await db.EmailOtpChallenges.AsNoTracking().SingleAsync(t => t.UserId == userId);
        challenge.CodeHash.Should().Be(otpHash);
        challenge.AttemptCount.Should().Be(2, "existing OTP state is preserved");
        (await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.UserId == userId))
            .TokenHash.Should().Be(refreshHash, "existing refresh-token rows are preserved");
    }

    [Fact]
    public async Task Down_RemovesOnlyTheResetTable_AndPreservesExistingRows()
    {
        await using var db = NewDbContext();
        await db.Database.EnsureDeletedAsync();

        var migrator = db.Database.GetService<IMigrator>();
        // Stop exactly at the reset migration: rolling back to its predecessor then executes
        // only this migration's Down, which is what the test verifies.
        await migrator.MigrateAsync("20261020184055_AddPasswordResetTokens");

        var userId = Guid.NewGuid();
        var email = $"reset-down-{Guid.NewGuid():N}@example.com";
        var linkHash = Hash();
        var otpHash = Hash();
        var refreshHash = Hash();
        var resetHash = Hash();

        await LegacySchemaSeed.IdentityUserAsync(db, userId, email);
        await LegacySchemaSeed.DomainUserAsync(db, userId, email);
        await LegacySchemaSeed.EmailVerificationTokenAsync(db, userId, linkHash);
        await LegacySchemaSeed.EmailOtpChallengeAsync(db, userId, otpHash);
        await LegacySchemaSeed.RefreshTokenAsync(db, userId, refreshHash);
        await LegacySchemaSeed.PasswordResetTokenAsync(db, userId, resetHash);

        await migrator.MigrateAsync(PreviousMigration);

        (await TableExistsAsync(db, "PasswordResetTokens")).Should().BeFalse(
            "Down removes the additive reset table and nothing else");

        // The target schema predates Users.Status/AspNetUsers.Status, so read the preserved
        // rows with raw SQL instead of the current EF model.
        (await db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS [Value] FROM AspNetUsers WHERE Id = {0} AND RequiresEmailVerification = 1",
            userId).SingleAsync()).Should().Be(1);
        (await db.Database.SqlQueryRaw<string>(
            "SELECT TokenHash AS [Value] FROM EmailVerificationTokens WHERE UserId = {0}",
            userId).SingleAsync()).Should().Be(linkHash);
        (await db.Database.SqlQueryRaw<string>(
            "SELECT CodeHash AS [Value] FROM EmailOtpChallenges WHERE UserId = {0}",
            userId).SingleAsync()).Should().Be(otpHash);
        (await db.Database.SqlQueryRaw<string>(
            "SELECT TokenHash AS [Value] FROM RefreshTokens WHERE UserId = {0}",
            userId).SingleAsync()).Should().Be(refreshHash,
            "Down leaves existing refresh-token rows untouched");
        (await db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS [Value] FROM EmailVerificationTokens WHERE UserId = {0} AND ConsumedAt IS NULL",
            userId).SingleAsync()).Should().Be(1);
        (await TableExistsAsync(db, "EmailVerificationTokens")).Should().BeTrue();
        (await TableExistsAsync(db, "EmailOtpChallenges")).Should().BeTrue();
        (await TableExistsAsync(db, "RefreshTokens")).Should().BeTrue();
    }

    private static string Hash() => Convert.ToHexString(
        System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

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
            "SELECT c.name FROM sys.index_columns ic " +
            "JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id " +
            "WHERE ic.object_id = OBJECT_ID(@table) AND ic.index_id = " +
            "(SELECT index_id FROM sys.indexes WHERE object_id = OBJECT_ID(@table) AND name = @index) " +
            "ORDER BY ic.key_ordinal";
        AddParameter(command, "@table", table);
        AddParameter(command, "@index", index);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            result.Add(reader.GetString(0));
        return result.ToArray();
    }

    private static async Task<bool> TableExistsAsync(AppDbContext db, string table)
    {
        var connection = await OpenAsync(db);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CASE WHEN OBJECT_ID(@table) IS NULL THEN 0 ELSE 1 END";
        AddParameter(command, "@table", table);
        return Convert.ToInt32(await command.ExecuteScalarAsync()) == 1;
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
