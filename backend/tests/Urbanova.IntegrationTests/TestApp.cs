using System.Diagnostics;
using HealthChecks.SqlServer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Urbanova.Application.Email;
using Urbanova.Infrastructure.Persistence;
using Xunit;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Single source of truth for integration-test host wiring and the database-isolation safety
/// guard. Integration tests must only ever create, migrate or delete the dedicated LocalDB
/// test databases below — never <c>Urbanova_Dev</c> (or any other development/production
/// database).
/// <para>
/// Why the DbContext is re-registered instead of overriding configuration: <c>Program.cs</c>
/// reads <c>ConnectionStrings:UrbanovaDb</c> while registering services (DbContext + the
/// "urbanova-db" health probe) — before <c>WithWebHostBuilder</c>'s
/// <c>ConfigureAppConfiguration</c> callbacks are applied — so a configuration-only override
/// silently lost to <c>appsettings.Development.json</c> and every test targeted
/// <c>Urbanova_Dev</c>. The working hook is <c>ConfigureTestServices</c>, which runs after
/// the app's own registrations (the same mechanism the VULN-003 hasher probe uses).
/// </para>
/// </summary>
internal static class TestApp
{
    /// <summary>The shared scratch database used by most integration tests.</summary>
    public const string TestDatabase = "Urbanova_Test";

    /// <summary>Dedicated scratch database for the company-directory tests.</summary>
    public const string CompaniesTestDatabase = "Urbanova_Test_Companies";

    /// <summary>Dedicated scratch database for the rate-limit tests.</summary>
    public const string RateLimitTestDatabase = "Urbanova_Test_RateLimit";

    /// <summary>
    /// Dedicated scratch database for <see cref="TestDatabaseIsolationTests"/>, which drops and
    /// recreates its catalog to prove the health probe follows the configured database.
    /// </summary>
    public const string IsolationTestDatabase = "Urbanova_Test_Isolation";

    /// <summary>
    /// Dedicated scratch database for the non-migration suites that keep their own per-test
    /// hosts/DI overrides. The catalog is migrated once and Respawn-reset before each test, so
    /// no suite deletes the collection-owned <see cref="TestDatabase"/>.
    /// </summary>
    public const string ExclusiveTestDatabase = "Urbanova_Test_Exclusive";

    /// <summary>
    /// Dedicated scratch database for the migration-verification suites. They intentionally
    /// drop, migrate up/down and inspect pristine schemas, so they must never share a catalog
    /// with the Respawn-managed suites.
    /// </summary>
    public const string MigrationTestDatabase = "Urbanova_Test_Migration";

    internal static readonly string LocalDbServer = ResolveSqlServer();

    private static string ResolveSqlServer()
    {
        var overrideServer = Environment.GetEnvironmentVariable("URBANOVA_TEST_SQL_SERVER");
        if (!string.IsNullOrWhiteSpace(overrideServer))
            return overrideServer;

        var localDbExe = FindSqlLocalDbExe();
        if (localDbExe is not null)
        {
            EnsureLocalDbStarted(localDbExe);
            return @"(localdb)\MSSQLLocalDB";
        }

        return @".\SQLEXPRESS";
    }

    private static string? FindSqlLocalDbExe()
    {
        string[] candidates =
        [
            @"C:\Program Files\Microsoft SQL Server\160\Tools\Binn\SqlLocalDB.exe",
            @"C:\Program Files\Microsoft SQL Server\150\Tools\Binn\SqlLocalDB.exe",
            @"C:\Program Files\Microsoft SQL Server\140\Tools\Binn\SqlLocalDB.exe",
            @"C:\Program Files\Microsoft SQL Server\130\Tools\Binn\SqlLocalDB.exe",
        ];

        var found = candidates.FirstOrDefault(File.Exists);
        if (found is not null)
            return found;

        var pathDirs = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator) ?? [];
        foreach (var dir in pathDirs)
        {
            if (string.IsNullOrWhiteSpace(dir))
                continue;
            var candidate = Path.Combine(dir.Trim(), "SqlLocalDB.exe");
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    private static void EnsureLocalDbStarted(string exePath)
    {
        try
        {
            using var start = Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = "start MSSQLLocalDB",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            start?.WaitForExit(10000);

            if (start?.ExitCode != 0)
            {
                using var create = Process.Start(new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = "create MSSQLLocalDB",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                });
                create?.WaitForExit(10000);

                using var start2 = Process.Start(new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = "start MSSQLLocalDB",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                });
                start2?.WaitForExit(10000);
            }
        }
        catch
        {
            // Best effort; let test connection surface any remaining connectivity issue.
        }
    }

    private static readonly string[] AllowedTestDatabases =
    [
        TestDatabase,
        CompaniesTestDatabase,
        RateLimitTestDatabase,
        IsolationTestDatabase,
        ExclusiveTestDatabase,
        MigrationTestDatabase,
    ];

    /// <summary>Connection string for a verified test database; throws for anything else.</summary>
    public static string ConnectionStringFor(string databaseName)
    {
        EnsureAllowedTestDatabase(databaseName);
        return $"Server={LocalDbServer};Database={databaseName};Trusted_Connection=True;TrustServerCertificate=True";
    }

    /// <summary>
    /// Test-only DbContext re-registration that preserves the guarded connection string and
    /// retry/migration wiring while attaching an EF interceptor used to coordinate races or
    /// inject transaction-boundary failures. No production hook is involved.
    /// </summary>
    public static void ReRegisterAppDbContext(
        IServiceCollection services, string databaseName, IInterceptor interceptor)
    {
        var testCs = ConnectionStringFor(databaseName);

        services.RemoveAll<AppDbContext>();
        services.RemoveAll<DbContextOptions>();
        services.RemoveAll<DbContextOptions<AppDbContext>>();
        services.AddDbContext<AppDbContext>((_, options) =>
        {
            options.UseSqlServer(testCs, sql =>
            {
                sql.EnableRetryOnFailure();
                sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName);
            });
            options.AddInterceptors(interceptor);
            options.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
        });
    }

    /// <summary>
    /// Safety guard, layer 1: fails fast when the caller asks for anything that is not one of
    /// the dedicated test databases — this is what makes <c>Urbanova_Dev</c> (and production
    /// names) impossible to target, even by accident.
    /// </summary>
    public static void EnsureAllowedTestDatabase(string databaseName)
    {
        if (!AllowedTestDatabases.Contains(databaseName, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Refusing to point integration tests at database '{databaseName}'. " +
                $"Allowed test databases: {string.Join(", ", AllowedTestDatabases)}.");
        }
    }

    /// <summary>
    /// Builds the standard test host for <paramref name="databaseName"/> and verifies the
    /// ACTUAL resolved database before returning (layer 2 of the guard — never assume the
    /// wiring worked).
    /// </summary>
    /// <param name="databaseName">One of the dedicated test databases.</param>
    /// <param name="appConfiguration">
    /// Extra runtime configuration (e.g. <c>PriceCatalog:Path</c> in CostTests), applied
    /// through the regular configuration pipeline. Note: this hook only reaches reads that
    /// happen after host configuration exists (lazily-bound options); it cannot repoint the
    /// registration-time reads in <c>Program.cs</c> — that is why the database wiring below
    /// goes through <c>ConfigureTestServices</c> instead.
    /// </param>
    /// <param name="configureTestServices">
    /// Class-specific DI adjustments, applied after the database-isolation re-registration.
    /// </param>
    public static WebApplicationFactory<Program> CreateFactory(
        string databaseName = TestDatabase,
        IDictionary<string, string?>? appConfiguration = null,
        Action<IServiceCollection>? configureTestServices = null)
    {
        var testCs = ConnectionStringFor(databaseName);

        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            // Pin the environment the suite has always relied on (swagger + development
            // fallbacks for the signing key); the host's own configuration supplies both.
            builder.UseEnvironment("Development");

            if (appConfiguration is { Count: > 0 })
            {
                builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(appConfiguration));
            }

            builder.ConfigureTestServices(services =>
            {
                // Repoint EVERY consumer that captured the connection string at
                // registration time in Program.cs:
                // 1) the AppDbContext registration,
                services.RemoveAll<AppDbContext>();
                services.RemoveAll<DbContextOptions>();
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.AddDbContext<AppDbContext>(o =>
                {
                    o.UseSqlServer(testCs, sql =>
                {
                    sql.EnableRetryOnFailure();
                    sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName);
                });
                o.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
                });

                // 2) the "urbanova-db" readiness probe.
                services.PostConfigure<HealthCheckServiceOptions>(options =>
                {
                    var registrations = options.Registrations
                        .Where(r => r.Name == "urbanova-db")
                        .ToArray();
                    foreach (var registration in registrations)
                    {
                        options.Registrations.Remove(registration);
                        options.Registrations.Add(new HealthCheckRegistration(
                            registration.Name,
                            _ => new SqlServerHealthCheck(new SqlServerHealthCheckOptions
                            {
                                ConnectionString = testCs,
                            }),
                            registration.FailureStatus,
                            registration.Tags,
                            registration.Timeout));
                    }
                });

                // 3) Email isolation: no test ever delivers real mail or writes drop files.
                // Deliveries are captured in memory (TestEmailSink); classes may still
                // replace IEmailSender themselves via configureTestServices below.
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<TestEmailSink>();
                services.AddSingleton<IEmailSender>(sp => sp.GetRequiredService<TestEmailSink>());

                configureTestServices?.Invoke(services);
            });
        });

        AssertResolvedTestDatabase(factory, databaseName);
        return factory;
    }

    /// <summary>
    /// Safety guard, layer 2: builds the host and verifies the ACTUAL connection the app's
    /// <see cref="AppDbContext"/> resolves to — server, database name, and that the name is a
    /// dedicated test database. Throws when anything points at a development/production
    /// database, failing the test setup instead of silently polluting `Urbanova_Dev`.
    /// </summary>
    public static void AssertResolvedTestDatabase(
        WebApplicationFactory<Program> factory, string expectedDatabaseName)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        AssertResolvedTestDatabase(db, expectedDatabaseName);
    }

    /// <summary>
    /// Same verification for tests that build their <see cref="AppDbContext"/> directly from a
    /// connection string instead of through the web host.
    /// </summary>
    public static void AssertResolvedTestDatabase(AppDbContext db, string expectedDatabaseName)
    {
        var connection = db.Database.GetDbConnection();
        var parsed = new SqlConnectionStringBuilder(connection.ConnectionString);
        var resolvedDatabase = parsed.InitialCatalog;
        var resolvedServer = parsed.DataSource;

        EnsureAllowedTestDatabase(resolvedDatabase);

        if (!string.Equals(resolvedServer, LocalDbServer, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Integration-test host resolved server '{resolvedServer}' but tests must stay on " +
                $"'{LocalDbServer}'.");
        }

        if (!string.Equals(resolvedDatabase, expectedDatabaseName, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Integration-test host resolved database '{resolvedDatabase}' but the fixture expected " +
                $"'{expectedDatabaseName}'. Refusing to run tests against the wrong database.");
        }
    }
}

/// <summary>
/// Class fixture exposing the standard guarded test host (see <see cref="TestApp"/>); used by
/// test classes that only need a shared client, without per-test schema rebuilds.
/// </summary>
public sealed class TestAppFixture : IAsyncLifetime
{
    public WebApplicationFactory<Program> Factory { get; private set; } = null!;

    public Task InitializeAsync()
    {
        Factory = TestApp.CreateFactory();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await Factory.DisposeAsync();
}

