using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Domain;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Verifies the Module 5 recovery index migration against the real SQL Server (LocalDB)
/// production provider on the dedicated <see cref="TestApp.MigrationTestDatabase"/> catalog:
/// existing successful runs survive the forward migration, the new filtered index permits a
/// historical stale success beside the current one, and rollback never deletes or rewrites
/// history. Assertions cover the exact index predicate, not just the presence of column words.
/// </summary>
public sealed class AnalysisRunRecoveryMigrationTests : IAsyncLifetime
{
    private const string PreviousMigration = "20261105034113_AddModule4EnvironmentalDataFoundation";
    private const string RecoveryMigration = "20261106170600_EnforceCurrentSuccessfulAnalysisRunUniqueness";
    private static readonly string SharedHash = new('a', 64);

    private WebApplicationFactory<Program> _factory = null!;

    public async Task InitializeAsync()
    {
        _factory = TestApp.CreateFactory(TestApp.MigrationTestDatabase);

        await using var db = NewDbContext();
        TestApp.AssertResolvedTestDatabase(db, TestApp.MigrationTestDatabase);
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private AppDbContext NewDbContext()
    {
        var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<AppDbContext>();
    }

    [Fact]
    public async Task ForwardMigration_PreservesSuccessfulRun_AndAllowsHistoricalStaleSuccess()
    {
        Guid originalRunId;
        string originalInputSnapshot;
        string originalConfigSnapshot;
        string originalValues;

        await using (var db = NewDbContext())
        {
            await db.Database.EnsureDeletedAsync();
            var migrator = db.Database.GetService<IMigrator>();
            await migrator.MigrateAsync(PreviousMigration);

            var (projectId, runId) = await SeedRunAsync(db, SharedHash, runIsCurrent: true, completed: true);
            originalRunId = runId;

            var seeded = await db.AnalysisRuns.AsNoTracking().Include(r => r.Result)
                .SingleAsync(r => r.Id == runId);
            originalInputSnapshot = seeded.InputSnapshotJson;
            originalConfigSnapshot = seeded.ConfigSnapshotJson;
            originalValues = seeded.Result!.ValuesJson;

            var before = await ReadIndexAsync(db);
            before.Exists.Should().BeTrue();
            before.IsUnique.Should().BeTrue();
            NormalizeFilter(before.Filter!).Should().Be("[Status]=(2)",
                "the pre-recovery index constrained every successful row regardless of currentness");

            await migrator.MigrateAsync();

            var migrated = await db.AnalysisRuns.AsNoTracking().Include(r => r.Result)
                .SingleAsync(r => r.Id == runId);
            migrated.ProjectId.Should().Be(projectId);
            migrated.InputHash.Should().Be(SharedHash);
            migrated.Status.Should().Be(AnalysisStatus.Succeeded);
            migrated.IsCurrent.Should().BeTrue("the migration must not change existing currentness");
            migrated.InputSnapshotJson.Should().Be(originalInputSnapshot);
            migrated.ConfigSnapshotJson.Should().Be(originalConfigSnapshot);
            migrated.Result.Should().NotBeNull();
            migrated.Result!.ValuesJson.Should().Be(originalValues);
            migrated.CompletedAt.Should().NotBeNull();

            var after = await ReadIndexAsync(db);
            after.Exists.Should().BeTrue("the deduplication index must still exist");
            after.IsUnique.Should().BeTrue("the index must enforce uniqueness");
            after.HasFilter.Should().BeTrue("uniqueness must apply only to a filtered subset");
            NormalizeFilter(after.Filter!).Should().Be(
                "[Status]=(2)AND[IsCurrent]=(1)",
                "uniqueness now protects the current successful identity only");

            (await ReadIndexColumnsAsync(db)).Should().Equal(new[] { "ProjectId", "InputHash" },
                "the identity key remains exactly (ProjectId, InputHash)");
        }

        // A stale historical success with the same identity is allowed after recovery records exist.
        Guid historicalRunId;
        const string historicalInputSnapshot = """{"seed":"historical"}""";
        const string historicalConfigSnapshot = """{"seed":"historical-config"}""";
        const string historicalValues = """[{"polygonIndex":0,"value":31.0}]""";

        await using (var db = NewDbContext())
        {
            var (projectId, _) = await ReadSingleRunAsync(db);
            var stale = NewRun(projectId, SharedHash, isCurrent: false);
            stale.InputSnapshotJson = historicalInputSnapshot;
            stale.ConfigSnapshotJson = historicalConfigSnapshot;
            stale.Result = NewResult(stale.Id, historicalValues);
            db.AnalysisRuns.Add(stale);
            await db.SaveChangesAsync();
            historicalRunId = stale.Id;
        }

        // A second CURRENT success for the same identity is still rejected by the exact index.
        await using (var db = NewDbContext())
        {
            var (projectId, _) = await ReadSingleRunAsync(db);
            db.AnalysisRuns.Add(NewRun(projectId, SharedHash, isCurrent: true));
            var insert = () => db.SaveChangesAsync();
            var thrown = await insert.Should().ThrowAsync<DbUpdateException>();
            var sql = FindSqlException(thrown.Which);
            sql.Should().NotBeNull("the rejection must come from SQL Server");
            sql!.Number.Should().BeOneOf(2601, 2627);
            sql.Message.Should().Contain("IX_AnalysisRuns_ProjectId_InputHash",
                "the exact deduplication index must reject the second current success");
        }

        await using (var db = NewDbContext())
        {
            var rows = await db.AnalysisRuns.AsNoTracking().Include(r => r.Result)
                .Where(r => r.InputHash == SharedHash)
                .OrderBy(r => r.IsCurrent)
                .ToArrayAsync();

            rows.Should().HaveCount(2, "neither historical nor current evidence may be deleted");
            rows.Count(r => r.Status == AnalysisStatus.Succeeded && r.IsCurrent).Should().Be(1);
            rows.Count(r => r.Status == AnalysisStatus.Succeeded && !r.IsCurrent).Should().Be(1);

            var current = rows.Single(r => r.Id == originalRunId);
            current.IsCurrent.Should().BeTrue();
            current.InputSnapshotJson.Should().Be(originalInputSnapshot);
            current.ConfigSnapshotJson.Should().Be(originalConfigSnapshot);
            current.Result!.ValuesJson.Should().Be(originalValues);

            var historical = rows.Single(r => r.Id == historicalRunId);
            historical.IsCurrent.Should().BeFalse("a historical row is never promoted");
            historical.Status.Should().Be(AnalysisStatus.Succeeded);
            historical.InputSnapshotJson.Should().Be(historicalInputSnapshot);
            historical.ConfigSnapshotJson.Should().Be(historicalConfigSnapshot);
            historical.Result.Should().NotBeNull("historical result content is retained");
            historical.Result!.ValuesJson.Should().Be(historicalValues);
        }
    }

    [Fact]
    public async Task Rollback_WithRecoveryHistory_IsDetected_AndNeverDeletesOrRewritesRows()
    {
        Guid originalRunId;
        Guid historicalRunId;
        string originalInputSnapshot;
        string originalConfigSnapshot;
        string originalValues;
        const string historicalInputSnapshot = """{"seed":"historical"}""";
        const string historicalConfigSnapshot = """{"seed":"historical-config"}""";
        const string historicalValues = """[{"polygonIndex":0,"value":29.5}]""";
        string[] migrationsBeforeRollback;

        await using (var db = NewDbContext())
        {
            await db.Database.EnsureDeletedAsync();
            var migrator = db.Database.GetService<IMigrator>();
            await migrator.MigrateAsync(PreviousMigration);

            var (projectId, runId) = await SeedRunAsync(db, SharedHash, runIsCurrent: true, completed: true);
            originalRunId = runId;

            await migrator.MigrateAsync();

            var seeded = await db.AnalysisRuns.AsNoTracking().Include(r => r.Result)
                .SingleAsync(r => r.Id == runId);
            originalInputSnapshot = seeded.InputSnapshotJson;
            originalConfigSnapshot = seeded.ConfigSnapshotJson;
            originalValues = seeded.Result!.ValuesJson;

            var stale = NewRun(projectId, SharedHash, isCurrent: false);
            stale.InputSnapshotJson = historicalInputSnapshot;
            stale.ConfigSnapshotJson = historicalConfigSnapshot;
            stale.Result = NewResult(stale.Id, historicalValues);
            db.AnalysisRuns.Add(stale);
            await db.SaveChangesAsync();
            historicalRunId = stale.Id;

            // Later migrations (for example AddScientificProjectLink) were added after the
            // recovery migration. Roll them back first so this test isolates the recovery
            // rollback and can verify that a failed recovery rollback preserves its own history.
            await migrator.MigrateAsync(RecoveryMigration);

            migrationsBeforeRollback = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
            migrationsBeforeRollback.Should().Contain(RecoveryMigration);

            var rollback = () => migrator.MigrateAsync(PreviousMigration);
            var thrown = await rollback.Should().ThrowAsync<Exception>(
                "the previous unique index cannot coexist with recovery history");

            var sql = FindSqlException(thrown.Which);
            sql.Should().NotBeNull("the unsafe rollback must fail with the intended SQL error");
            sql!.Number.Should().Be(50000);
            sql.Message.Should().Contain(
                "Cannot roll back EnforceCurrentSuccessfulAnalysisRunUniqueness");
            sql.Message.Should().Contain("share an (ProjectId, InputHash) identity");
            sql.Message.Should().Contain("never deletes data");

            (await db.Database.GetAppliedMigrationsAsync()).Should().Equal(
                migrationsBeforeRollback,
                "the failed rollback must roll back transactionally and preserve migration history");

            // Re-apply the later migrations so the current EF model can read the rows that the
            // failed recovery rollback preserved.
            await migrator.MigrateAsync();
        }

        await using (var db = NewDbContext())
        {
            var rows = await db.AnalysisRuns.AsNoTracking().Include(r => r.Result)
                .Where(r => r.Id == originalRunId || r.Id == historicalRunId)
                .ToArrayAsync();

            rows.Should().HaveCount(2, "rollback detection must never delete historical rows");

            var original = rows.Single(r => r.Id == originalRunId);
            original.Status.Should().Be(AnalysisStatus.Succeeded);
            original.IsCurrent.Should().BeTrue("the current row is not demoted");
            original.InputSnapshotJson.Should().Be(originalInputSnapshot);
            original.ConfigSnapshotJson.Should().Be(originalConfigSnapshot);
            original.Result.Should().NotBeNull();
            original.Result!.ValuesJson.Should().Be(originalValues);

            var historical = rows.Single(r => r.Id == historicalRunId);
            historical.Status.Should().Be(AnalysisStatus.Succeeded);
            historical.IsCurrent.Should().BeFalse("the historical row is not promoted");
            historical.InputSnapshotJson.Should().Be(historicalInputSnapshot);
            historical.ConfigSnapshotJson.Should().Be(historicalConfigSnapshot);
            historical.Result.Should().NotBeNull();
            historical.Result!.ValuesJson.Should().Be(historicalValues);
        }
    }

    /// <summary>
    /// Seeds through explicit historical-schema columns because this helper runs while the
    /// database is still at <see cref="PreviousMigration"/>. The current EF model maps columns
    /// added by later migrations (for example <c>Projects.ScientificProjectId</c> and
    /// <c>Projects.SyntheticData</c>), which do not exist yet at that schema version.
    /// </summary>
    private static async Task<(Guid ProjectId, Guid RunId)> SeedRunAsync(
        AppDbContext db, string inputHash, bool runIsCurrent, bool completed = false)
    {
        var project = new Project
        {
            Id = Guid.NewGuid(),
            OwnerId = Guid.NewGuid(),
            Name = $"Recovery migration {Guid.NewGuid():N}",
            Status = ProjectStatus.Active,
        };

        var run = NewRun(project.Id, inputHash, runIsCurrent, completed);
        run.ConfigSnapshotJson = """{"seed":"original-config"}""";
        run.Result = NewResult(run.Id, """[{"polygonIndex":0,"value":33.0}]""");

        await LegacySchemaSeed.ProjectAsync(db, project);
        await LegacySchemaSeed.AnalysisRunWithResultAsync(db, run, run.Result);
        return (project.Id, run.Id);
    }

    private static AnalysisRun NewRun(
        Guid projectId, string inputHash, bool isCurrent, bool completed = false) =>
        new()
        {
            Id = Guid.NewGuid(),
            ProjectId = projectId,
            AnalysisType = "HeatAnalysis",
            EngineName = "HeatV01",
            EngineVersion = "0.1.0-mvp",
            ConfigVersion = "mvp-001",
            ConfigSnapshotJson = "{}",
            InputSnapshotJson = """{"seed":"forward"}""",
            InputHash = inputHash,
            Status = AnalysisStatus.Succeeded,
            StartedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            CompletedAt = completed || !isCurrent ? DateTimeOffset.UtcNow : null,
            IsCurrent = isCurrent,
        };

    private static AnalysisResult NewResult(Guid runId, string valuesJson) =>
        new()
        {
            AnalysisRunId = runId,
            Metric = "LandSurfaceTempProxy",
            Unit = "Celsius",
            ValuesJson = valuesJson,
            ClassificationSummaryJson = """{"acceptable":1,"moderate":0,"problemArea":0}""",
            ThermalZonesJson = "[]",
            WarningsJson = "[]",
            AssumptionsJson = "[]",
            IsEstimated = true,
            MethodProvenance = "test:recovery-migration",
        };

    private static async Task<(Guid ProjectId, Guid RunId)> ReadSingleRunAsync(AppDbContext db)
    {
        var run = await db.AnalysisRuns.AsNoTracking()
            .SingleAsync(r => r.InputHash == SharedHash && r.IsCurrent);
        return (run.ProjectId, run.Id);
    }

    private static async Task<(bool Exists, bool IsUnique, bool HasFilter, string? Filter)>
        ReadIndexAsync(AppDbContext db)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT i.is_unique, i.has_filter, i.filter_definition
            FROM sys.indexes AS i
            WHERE i.object_id = OBJECT_ID(N'dbo.AnalysisRuns')
              AND i.name = N'IX_AnalysisRuns_ProjectId_InputHash';
            """;

        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            return (false, false, false, null);

        return (true, reader.GetBoolean(0), reader.GetBoolean(1),
            reader.IsDBNull(2) ? null : reader.GetString(2));
    }

    private static async Task<string[]> ReadIndexColumnsAsync(AppDbContext db)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT c.name
            FROM sys.indexes AS i
            JOIN sys.index_columns AS ic
              ON ic.object_id = i.object_id AND ic.index_id = i.index_id
            JOIN sys.columns AS c
              ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE i.object_id = OBJECT_ID(N'dbo.AnalysisRuns')
              AND i.name = N'IX_AnalysisRuns_ProjectId_InputHash'
            ORDER BY ic.key_ordinal;
            """;

        var columns = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            columns.Add(reader.GetString(0));
        return columns.ToArray();
    }

    private static SqlException? FindSqlException(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException sql)
                return sql;
        }
        return null;
    }

    /// <summary>
    /// SQL Server stores the filter in a normalized form (<c>([Status]=(2) AND [IsCurrent]=(1))</c>).
    /// Collapse whitespace and outer parentheses so the assertion is exact about the predicate.
    /// </summary>
    private static string NormalizeFilter(string filter)
    {
        var compact = System.Text.RegularExpressions.Regex.Replace(filter, @"\s+", string.Empty);
        while (compact.Length > 1 && compact[0] == '(' && compact[^1] == ')')
            compact = compact[1..^1];
        return compact;
    }
}
