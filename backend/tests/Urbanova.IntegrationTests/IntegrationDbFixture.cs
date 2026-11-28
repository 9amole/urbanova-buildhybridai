using System.Net.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Respawn;
using Respawn.Graph;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Collection fixture that owns one guarded test host and the <see cref="TestApp.TestDatabase"/>
/// catalog for the <see cref="IntegrationDbCollection.Name"/> collection. EF migrations run once;
/// every test then starts from an empty schema reset by Respawn, which deletes data while keeping
/// <c>__EFMigrationsHistory</c> intact. This replaces the per-test
/// <c>EnsureDeletedAsync</c> + 16-migration replay that dominated suite runtime.
/// <para>
/// Isolation is still per test: Respawn clears every application table and the in-memory email
/// sink, and each client gets its own synthetic remote IP so per-IP rate-limit policies behave
/// exactly as they did when every test built its own host. Tests remain sequential (assembly-wide
/// parallelization stays disabled), so a single catalog is safe.
/// </para>
/// </summary>
public sealed class IntegrationDbFixture : IAsyncLifetime
{
    private readonly string _connectionString =
        TestApp.ConnectionStringFor(TestApp.TestDatabase);

    private SqlConnection _connection = null!;
    private Respawner _respawner = null!;
    private SeedDataRestorer _seedRestorer = null!;
    private int _clientSequence;

    /// <summary>The single guarded host shared by every test in the collection.</summary>
    public WebApplicationFactory<Program> Factory { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        Factory = TestApp.CreateFactory(configureTestServices: services =>
            services.AddSingleton<IStartupFilter, TestRemoteIpStartupFilter>());

        // Start from a pristine catalog once, then migrate exactly like production.
        SqlConnection.ClearAllPools();
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureDeletedAsync();
            await db.Database.MigrateAsync();

            // EF's HasData rows are applied by migrations, not by the host. Respawn deletes
            // them with every other row, so capture them once (the recommendation rules are
            // reference data the API requires) and restore them after each reset.
            _seedRestorer = SeedDataRestorer.Capture(db);
        }

        _connection = new SqlConnection(_connectionString);
        await _connection.OpenAsync();
        _respawner = await Respawner.CreateAsync(_connection, new RespawnerOptions
        {
            DbAdapter = DbAdapter.SqlServer,
            TablesToIgnore = [new Table("__EFMigrationsHistory")],
            SchemasToInclude = ["dbo"],
        });
    }

    /// <summary>
    /// Creates a client whose requests carry a unique synthetic remote IP. Every client therefore
    /// sees its own rate-limit partitions, matching the per-test-host behavior the collection
    /// replaced.
    /// </summary>
    public HttpClient CreateClient()
    {
        var client = Factory.CreateClient();
        var id = Interlocked.Increment(ref _clientSequence);
        client.DefaultRequestHeaders.Add(
            TestRemoteIpStartupFilter.HeaderName,
            $"10.{(id >> 16) & 0xFF}.{(id >> 8) & 0xFF}.{id & 0xFF}");
        return client;
    }

    /// <summary>
    /// Resets the database to an empty, migrated state and clears captured email before a test.
    /// </summary>
    public async Task ResetAsync()
    {
        await _respawner.ResetAsync(_connection);
        await _seedRestorer.RestoreAsync(_connection);
        Factory.Services.GetRequiredService<TestEmailSink>().Clear();
    }

    public async Task DisposeAsync()
    {
        await _connection.DisposeAsync();
        await Factory.DisposeAsync();
    }
}

/// <summary>Name shared by the collection definition and every participating test class.</summary>
public static class IntegrationDbCollection
{
    public const string Name = "IntegrationDb";
}

/// <summary>Registers the shared host/database fixture for the integration collection.</summary>
[CollectionDefinition(IntegrationDbCollection.Name)]
public sealed class IntegrationDbCollectionDefinition : ICollectionFixture<IntegrationDbFixture>
{
}

/// <summary>
/// Base class for tests that share <see cref="IntegrationDbFixture"/>. The inherited
/// <see cref="InitializeAsync"/> resets data (Respawn) and captured email before each test; derived
/// classes call it first, then create their clients through <see cref="CreateClient"/> so remote-IP
/// isolation applies. The fixture, not the test class, owns the host and database lifetime.
/// </summary>
public abstract class IntegrationDbTestBase : IAsyncLifetime
{
    protected IntegrationDbTestBase(IntegrationDbFixture fixture) => Fixture = fixture;

    protected IntegrationDbFixture Fixture { get; }

    protected WebApplicationFactory<Program> Factory => Fixture.Factory;

    public virtual Task InitializeAsync() => Fixture.ResetAsync();

    public virtual Task DisposeAsync() => Task.CompletedTask;

    protected HttpClient CreateClient() => Fixture.CreateClient();
}
