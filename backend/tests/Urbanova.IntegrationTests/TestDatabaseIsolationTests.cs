using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Regression coverage for the integration-test database isolation (the wiring in
/// <see cref="TestApp"/>). Runs on its own <see cref="TestApp.IsolationTestDatabase"/> catalog so
/// dropping the database cannot disturb the collection-owned <see cref="TestApp.TestDatabase"/>.
/// Proves, against the real LocalDB instance:
/// 1) the safety guard rejects development/production database names outright,
/// 2) the host's resolved <see cref="AppDbContext"/> targets the isolation database, not
///    Urbanova_Dev,
/// 3) a write through the real API lands in the isolation database and never in Urbanova_Dev, and
/// 4) the "/health/ready" database probe also targets the isolation database (it goes Unhealthy
/// when only that database is removed while Urbanova_Dev still exists).
/// </summary>
public sealed class TestDatabaseIsolationTests : IAsyncLifetime
{
    /// <summary>
    /// Read-only negative probe used by the write-isolation test. Deliberately NOT routed
    /// through <see cref="TestApp"/> (whose guard forbids targeting that database at all);
    /// it is only ever used to verify the ABSENCE of a test row, never in setup/teardown.
    /// </summary>
    private static readonly string DevConnectionString =
        $"Server={TestApp.LocalDbServer};Database=Urbanova_Dev;Trusted_Connection=True;TrustServerCertificate=True";

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _factory = TestApp.CreateFactory(TestApp.IsolationTestDatabase);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();

        _client = _factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [Theory]
    [InlineData("Urbanova_Dev")]
    [InlineData("Urbanova")]
    [InlineData("Urbanova_Prod")]
    [InlineData("master")]
    public void SafetyGuard_RejectsDevelopmentAndProductionDatabaseNames(string databaseName)
    {
        var act = () => TestApp.ConnectionStringFor(databaseName);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage($"*{databaseName}*");
    }

    [Fact]
    public void ResolvedAppDbContext_TargetsIsolationTestDatabase_NotUrbanovaDev()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var connection = new SqlConnectionStringBuilder(db.Database.GetDbConnection().ConnectionString);
        connection.DataSource.Should().Be(TestApp.LocalDbServer);
        connection.InitialCatalog.Should().Be(TestApp.IsolationTestDatabase);
        connection.InitialCatalog.Should().NotBe("Urbanova_Dev");
    }

    [Fact]
    public async Task RegistrationWrite_LandsInIsolationTestDatabase_AndNeverInUrbanovaDev()
    {
        var email = $"isolation-{Guid.NewGuid():N}@example.com";
        var res = await _client.PostAsJsonAsync("/api/auth/register-with-company", new
        {
            fullName = "Isolation Tester",
            email,
            password = "Str0ng!Pass1",
            confirmPassword = "Str0ng!Pass1",
            role = "Engineer",
            company = new
            {
                name = $"Isolation Firm {Guid.NewGuid():N}",
                companyType = "Consulting Office",
                companySize = "11-50",
                industry = "Urban Planning",
                country = "United Arab Emirates",
                city = "Dubai",
            },
        });
        res.StatusCode.Should().Be(HttpStatusCode.Accepted);

        (await CountAspNetUsersAsync(
                TestApp.ConnectionStringFor(TestApp.IsolationTestDatabase), email))
            .Should().Be(1, "the registration must be persisted in the isolation test database");

        var devCount = await CountAspNetUsersAsync(DevConnectionString, email);
        (devCount is 0 or -1).Should().BeTrue(
            "Urbanova_Dev must never receive integration-test writes " +
            "(0 rows, or -1 when the database does not exist on a clean machine)");
    }

    [Fact]
    public async Task ReadyProbe_TargetsIsolationTestDatabase_NotTheDevelopmentDatabase()
    {
        (await _client.GetAsync("/health/ready")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Drop ONLY the isolation schema, then probe again: the isolation database no longer
        // exists while Urbanova_Dev does, so a healthy result would prove the probe reads
        // another database — the exact bug this suite guards against.
        SqlConnection.ClearAllPools(); // release pooled connections so DROP DATABASE can proceed
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureDeletedAsync();
        }

        var res = await _client.GetAsync("/health/ready");
        res.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable,
            "'urbanova-db' must target the isolation database: only that database was removed");

        // Restore the schema for the remaining tests in this class.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.MigrateAsync();
        }
    }

    /// <summary>Counts matching AspNetUsers rows; -1 when the database itself is absent.</summary>
    private static async Task<int> CountAspNetUsersAsync(string connectionString, string email)
    {
        await using var connection = new SqlConnection(connectionString);
        try
        {
            await connection.OpenAsync();
        }
        catch (SqlException ex) when (ex.Message.Contains("Cannot open database", StringComparison.OrdinalIgnoreCase))
        {
            return -1;
        }

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM AspNetUsers WHERE Email = @email";
        command.Parameters.AddWithValue("@email", email);
        return (int)(await command.ExecuteScalarAsync())!;
    }
}
