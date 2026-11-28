using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Respawn;
using Respawn.Graph;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Process-wide database reset for the non-migration suites that previously rebuilt
/// <see cref="TestApp.ExclusiveTestDatabase"/> with <c>EnsureDeletedAsync</c> +
/// <c>MigrateAsync</c> before every test. The catalog is created and migrated once; each test
/// then starts from a Respawn-cleared schema with the EF <c>HasData</c> reference rows restored.
/// <para>
/// Each test still creates and disposes its own host (and therefore its own DI overrides,
/// interceptors, email sink and rate-limit state); only the expensive schema rebuild is shared.
/// Assembly-wide parallelization is disabled, and the gate also protects the reset itself.
/// </para>
/// </summary>
internal static class ExclusiveTestDatabase
{
    private static readonly Lazy<Task<State>> Shared =
        new(State.CreateAsync, LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>Clears all data and restores EF seed rows for the next test.</summary>
    public static async Task ResetAsync()
    {
        var state = await Shared.Value;

        await Gate.WaitAsync();
        try
        {
            await state.Respawner.ResetAsync(state.Connection);
            await state.SeedRestorer.RestoreAsync(state.Connection);
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>
    /// Starts the database reset and builds the per-test host concurrently. The host does not
    /// touch the database during construction, so its build time hides most of the reset cost;
    /// the returned factory is safe to use only after this method completes.
    /// </summary>
    public static async Task<WebApplicationFactory<Program>> ResetAndCreateFactoryAsync(
        IDictionary<string, string?>? appConfiguration = null,
        Action<IServiceCollection>? configureTestServices = null)
    {
        var reset = ResetAsync();
        var factory = TestApp.CreateFactory(
            TestApp.ExclusiveTestDatabase, appConfiguration, configureTestServices);
        await reset;
        return factory;
    }

    private sealed class State
    {
        private readonly DbContextOptions<AppDbContext> _options;
        private SeedDataRestorer _seedRestorer = null!;

        private State(string connectionString)
        {
            ConnectionString = connectionString;
            _options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlServer(connectionString, sql =>
                {
                    sql.EnableRetryOnFailure();
                    sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName);
                })
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning))
                .Options;
        }

        public string ConnectionString { get; }

        public SqlConnection Connection { get; private set; } = null!;

        public Respawner Respawner { get; private set; } = null!;

        public SeedDataRestorer SeedRestorer => _seedRestorer;

        public static async Task<State> CreateAsync()
        {
            var state = new State(
                TestApp.ConnectionStringFor(TestApp.ExclusiveTestDatabase));

            SqlConnection.ClearAllPools();
            await using (var db = new AppDbContext(state._options))
            {
                TestApp.AssertResolvedTestDatabase(db, TestApp.ExclusiveTestDatabase);
                await db.Database.EnsureDeletedAsync();
                await db.Database.MigrateAsync();
                state._seedRestorer = SeedDataRestorer.Capture(db);
            }

            state.Connection = new SqlConnection(state.ConnectionString);
            await state.Connection.OpenAsync();
            state.Respawner = await Respawner.CreateAsync(state.Connection, new RespawnerOptions
            {
                DbAdapter = DbAdapter.SqlServer,
                TablesToIgnore = [new Table("__EFMigrationsHistory")],
                SchemasToInclude = ["dbo"],
            });

            return state;
        }
    }
}
