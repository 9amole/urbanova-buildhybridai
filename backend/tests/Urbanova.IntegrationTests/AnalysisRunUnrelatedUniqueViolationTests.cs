using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Application.Analysis;
using Urbanova.Application.Auth;
using Urbanova.Application.EngineeringFiles;
using Urbanova.Application.Projects;
using Urbanova.Domain;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Analysis;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Module 5 recovery guard: only a unique violation attributable to the exact deduplication
/// index <c>IX_AnalysisRuns_ProjectId_InputHash</c> may be interpreted as a lost insert race.
/// An unrelated unique constraint must surface as a failure, never as a successful replay, and
/// the failure must still persist the established Failed-run audit row.
/// <para>
/// Runs on the dedicated <see cref="TestApp.MigrationTestDatabase"/> catalog, which is recreated
/// for every test, so the extra test-only index can never leak into another suite.
/// </para>
/// </summary>
public sealed class AnalysisRunUnrelatedUniqueViolationTests : IAsyncLifetime
{
    private const string SquareGeoJson = """
        { "type": "FeatureCollection", "features": [
          { "type": "Feature", "properties": { "name": "Lot" },
            "geometry": { "type": "Polygon",
              "coordinates": [[[0,0],[2,0],[2,2],[0,2],[0,0]]] } } ] }
        """;

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _anon = null!;

    public async Task InitializeAsync()
    {
        _factory = TestApp.CreateFactory(TestApp.MigrationTestDatabase);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            TestApp.AssertResolvedTestDatabase(db, TestApp.MigrationTestDatabase);
            await db.Database.EnsureDeletedAsync();
            await db.Database.MigrateAsync();
        }

        _anon = _factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _anon.Dispose();
        await _factory.DisposeAsync();
    }

    private async Task<(HttpClient Client, Guid ProjectId, FileResponse File)> SetupAsync()
    {
        var reg = await _anon.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest($"m5u-{Guid.NewGuid():N}@example.com", "Str0ng!Pass1", null));
        reg.StatusCode.Should().Be(HttpStatusCode.Created);
        var auth = (await reg.Content.ReadFromJsonAsync<AuthResponse>())!;

        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        var site = new SiteInput("Unrelated Violation Site", 24.7136, 46.6753, null, "EPSG:4326", null);
        var projectResponse = await client.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Unrelated Violation Project", "Module 5 guard", site));
        projectResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var project = (await projectResponse.Content.ReadFromJsonAsync<ProjectResponse>())!;

        using var form = new MultipartFormDataContent
        {
            { new ByteArrayContent(Encoding.UTF8.GetBytes(SquareGeoJson)), "file", "lot.geojson" },
        };
        var upload = await client.PostAsync($"/api/projects/{project.Id}/files", form);
        upload.StatusCode.Should().Be(HttpStatusCode.Created);
        var file = (await upload.Content.ReadFromJsonAsync<FileResponse>())!;

        return (client, project.Id, file);
    }

    private async Task ExecuteSqlAsync(string sql)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        TestApp.AssertResolvedTestDatabase(db, TestApp.MigrationTestDatabase);
        await db.Database.ExecuteSqlRawAsync(sql);
    }

    private async Task<AnalysisRun[]> LoadRunsAsync(Guid projectId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.AnalysisRuns.AsNoTracking().Include(r => r.Result)
            .Where(r => r.ProjectId == projectId)
            .OrderBy(r => r.CreatedAt)
            .ToArrayAsync();
    }

    private async Task<SqlException> CaptureUniqueViolationAsync(
        string indexOrConstraintName, bool asConstraint)
    {
        await using var connection =
            new SqlConnection(TestApp.ConnectionStringFor(TestApp.MigrationTestDatabase));
        await connection.OpenAsync();

        var table = $"#Probe_{Guid.NewGuid():N}";
        await using var command = connection.CreateCommand();
        command.CommandText = asConstraint
            ? $"""
                CREATE TABLE [{table}] ([Key] int NOT NULL,
                    CONSTRAINT [{indexOrConstraintName}] UNIQUE ([Key]));
                INSERT INTO [{table}] ([Key]) VALUES (1);
                INSERT INTO [{table}] ([Key]) VALUES (1);
                """
            : $"""
                CREATE TABLE [{table}] ([Key] int NOT NULL);
                CREATE UNIQUE INDEX [{indexOrConstraintName}] ON [{table}] ([Key]);
                INSERT INTO [{table}] ([Key]) VALUES (1);
                INSERT INTO [{table}] ([Key]) VALUES (1);
                """;

        return await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync());
    }

    [Fact]
    public async Task Detector_MatchesOnlyTheCompleteDelimitedDeduplicationIndexIdentity()
    {
        // 2601 (unique index) naming the exact deduplication index is recoverable.
        var exactIndex = await CaptureUniqueViolationAsync(
            AnalysisService.DeduplicationIndexName, asConstraint: false);
        AnalysisService.IsDeduplicationUniqueViolation(
            new DbUpdateException("probe", exactIndex)).Should().BeTrue();

        // 2627 (unique constraint) naming the exact deduplication identifier is recoverable.
        var exactConstraint = await CaptureUniqueViolationAsync(
            AnalysisService.DeduplicationIndexName, asConstraint: true);
        AnalysisService.IsDeduplicationUniqueViolation(
            new DbUpdateException("probe", exactConstraint)).Should().BeTrue();

        // A different index whose name merely extends the deduplication name must NOT match:
        // a bare substring check would misclassify this as a lost race.
        var extendedIndex = await CaptureUniqueViolationAsync(
            $"{AnalysisService.DeduplicationIndexName}_TestUnrelated", asConstraint: false);
        AnalysisService.IsDeduplicationUniqueViolation(
            new DbUpdateException("probe", extendedIndex)).Should().BeFalse(
                "only the complete delimited index identity is the deduplication index");

        var extendedConstraint = await CaptureUniqueViolationAsync(
            $"{AnalysisService.DeduplicationIndexName}_TestUnrelated", asConstraint: true);
        AnalysisService.IsDeduplicationUniqueViolation(
            new DbUpdateException("probe", extendedConstraint)).Should().BeFalse();

        // A primary-key violation has a completely different identifier.
        await using var connection =
            new SqlConnection(TestApp.ConnectionStringFor(TestApp.MigrationTestDatabase));
        await connection.OpenAsync();
        var table = $"#Probe_{Guid.NewGuid():N}";
        await using var pkCommand = connection.CreateCommand();
        pkCommand.CommandText = $"""
            CREATE TABLE [{table}] ([Key] int NOT NULL CONSTRAINT [PK_Probe] PRIMARY KEY);
            INSERT INTO [{table}] ([Key]) VALUES (1);
            INSERT INTO [{table}] ([Key]) VALUES (1);
            """;
        var pkViolation = await Assert.ThrowsAsync<SqlException>(() => pkCommand.ExecuteNonQueryAsync());
        AnalysisService.IsDeduplicationUniqueViolation(
            new DbUpdateException("probe", pkViolation)).Should().BeFalse();
    }

    [Fact]
    public async Task UnrelatedUniqueIndexViolation_Propagates_AndPersistsFailedAuditRow()
    {
        var (client, projectId, file) = await SetupAsync();

        var first = await client.PostAsJsonAsync($"/api/projects/{projectId}/analysis",
            new AnalyzeRequest(file.Id, new() { ["vegetationCoverPct"] = 20.0 }));
        first.StatusCode.Should().Be(HttpStatusCode.Created);
        var seeded = (await first.Content.ReadFromJsonAsync<AnalysisRunResponse>())!;
        seeded.IsCurrent.Should().BeTrue();

        // Test-only index whose NAME is a superstring of the deduplication index and whose KEY
        // is unrelated. A vague substring match would treat this as the deduplication race.
        var unrelatedIndex = $"{AnalysisService.DeduplicationIndexName}_TestUnrelated";
        var created = false;
        try
        {
            await ExecuteSqlAsync($"""
                CREATE UNIQUE INDEX [{unrelatedIndex}]
                ON [dbo].[AnalysisRuns] ([ProjectId], [AnalysisType])
                WHERE [Status] = 2;
                """);
            created = true;

            // Different parameters => a different logical identity, so this request is not a
            // deduplication replay. Its Succeeded insert collides with the unrelated index.
            var attempt = await client.PostAsJsonAsync($"/api/projects/{projectId}/analysis",
                new AnalyzeRequest(file.Id, new() { ["vegetationCoverPct"] = 55.0 }));

            attempt.StatusCode.Should().Be(HttpStatusCode.InternalServerError,
                "an unrelated unique violation must propagate, never replay a successful run");
            (await attempt.Content.ReadAsStringAsync()).Should().Contain("ANALYSIS_FAILED");

            var rows = await LoadRunsAsync(projectId);
            rows.Count(r => r.Status == AnalysisStatus.Succeeded && r.IsCurrent)
                .Should().Be(1, "the unrelated violation must not create a second success");
            rows.Single(r => r.Status == AnalysisStatus.Succeeded).Id.Should().Be(seeded.RunId);

            var failed = rows.Single(r => r.Status == AnalysisStatus.Failed);
            failed.IsCurrent.Should().BeFalse();
            failed.Result.Should().BeNull(
                "a Failed audit row must never carry partial-valid result evidence");
        }
        finally
        {
            if (created)
            {
                await ExecuteSqlAsync(
                    $"DROP INDEX IF EXISTS [{unrelatedIndex}] ON [dbo].[AnalysisRuns];");
            }
        }
    }
}
