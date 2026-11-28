using Microsoft.EntityFrameworkCore;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Raw-SQL row seeding for migration tests. When a test stops the database at an older
/// migration, the current EF model no longer matches that schema (for example the RBAC
/// migration adds <c>Users.Status</c> and <c>AspNetUsers.Status</c>). EF entities always
/// write every mapped column, so these helpers insert only columns that exist at the
/// target migration and let later migrations apply their defaults.
/// </summary>
internal static class LegacySchemaSeed
{
    public static async Task IdentityUserAsync(
        AppDbContext db,
        Guid userId,
        string email,
        bool requiresEmailVerification = true,
        string displayName = "Migration Test User",
        bool lockoutEnabled = false)
    {
        var normalized = email.ToUpperInvariant();
        var securityStamp = Guid.NewGuid().ToString();
        var concurrencyStamp = Guid.NewGuid().ToString();

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO AspNetUsers
                (Id, DisplayName, CreatedAt, UserName, NormalizedUserName, Email, NormalizedEmail,
                 EmailConfirmed, SecurityStamp, ConcurrencyStamp, PhoneNumberConfirmed,
                 TwoFactorEnabled, LockoutEnabled, AccessFailedCount, RequiresEmailVerification)
            VALUES
                ({userId}, {displayName}, SYSDATETIMEOFFSET(), {email}, {normalized}, {email},
                 {normalized}, {false}, {securityStamp}, {concurrencyStamp}, {false}, {false},
                 {lockoutEnabled}, {0}, {requiresEmailVerification});
            """);
    }

    public static async Task DomainUserAsync(
        AppDbContext db,
        Guid userId,
        string email,
        string displayName = "Migration Test User")
        => await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO Users (Id, Email, DisplayName, CreatedAt, UpdatedAt, CreatedBy)
            VALUES ({userId}, {email}, {displayName},
                    SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET(), {userId});
            """);

    public static async Task EmailVerificationTokenAsync(
        AppDbContext db,
        Guid userId,
        string tokenHash,
        DateTimeOffset? expiresAt = null)
    {
        var expiry = expiresAt ?? DateTimeOffset.UtcNow.AddHours(1);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO EmailVerificationTokens
                (Id, UserId, TokenHash, ExpiresAt, CreatedAt, UpdatedAt, CreatedBy)
            VALUES ({Guid.NewGuid()}, {userId}, {tokenHash}, {expiry},
                    SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET(), {userId});
            """);
    }

    public static async Task EmailOtpChallengeAsync(
        AppDbContext db,
        Guid userId,
        string codeHash,
        int attemptCount = 0)
    {
        var expiry = DateTimeOffset.UtcNow.AddMinutes(10);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO EmailOtpChallenges
                (Id, UserId, CodeHash, ExpiresAt, AttemptCount, CreatedAt, UpdatedAt, CreatedBy)
            VALUES ({Guid.NewGuid()}, {userId}, {codeHash}, {expiry}, {attemptCount},
                    SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET(), {userId});
            """);
    }

    public static async Task RefreshTokenAsync(AppDbContext db, Guid userId, string tokenHash)
    {
        var expiry = DateTimeOffset.UtcNow.AddDays(7);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO RefreshTokens
                (Id, UserId, TokenHash, ExpiresAt, CreatedAt, UpdatedAt, CreatedBy)
            VALUES ({Guid.NewGuid()}, {userId}, {tokenHash}, {expiry},
                    SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET(), {userId});
            """);
    }

    public static async Task PasswordResetTokenAsync(AppDbContext db, Guid userId, string tokenHash)
    {
        var expiry = DateTimeOffset.UtcNow.AddMinutes(30);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO PasswordResetTokens
                (Id, UserId, TokenHash, ExpiresAt, CreatedAt, UpdatedAt, CreatedBy)
            VALUES ({Guid.NewGuid()}, {userId}, {tokenHash}, {expiry},
                    SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET(), {userId});
            """);
    }

    /// <summary>
    /// Insert a project using the columns present at the migration the test has stopped on.
    /// <c>Projects.ScientificProjectId</c> and <c>Projects.SyntheticData</c> are intentionally
    /// omitted: they are added later by <c>AddScientificProjectLink</c>, and EF entities would
    /// write the current model's columns against the older schema.
    /// </summary>
    public static async Task ProjectAsync(AppDbContext db, Project project)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO Projects
                (Id, OwnerId, Name, Description, Status, CreatedAt, UpdatedAt, CreatedBy)
            VALUES
                ({project.Id}, {project.OwnerId}, {project.Name}, {project.Description},
                 {(int)project.Status}, {project.CreatedAt}, {project.UpdatedAt},
                 {project.CreatedBy});
            """);
    }

    /// <summary>
    /// Insert an analysis run and its result using only columns present before the recovery
    /// migration. The run/result objects supply the values; heading columns are explicit so a
    /// richer current EF model is never written to a historical schema.
    /// </summary>
    public static async Task AnalysisRunWithResultAsync(
        AppDbContext db,
        AnalysisRun run,
        AnalysisResult result)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO AnalysisRuns
                (Id, ProjectId, AnalysisType, EngineName, EngineVersion, ConfigVersion,
                 ConfigSnapshotJson, InputSnapshotJson, InputHash, Status, ErrorCode,
                 StartedAt, CompletedAt, IsCurrent, CreatedAt, UpdatedAt, CreatedBy)
            VALUES
                ({run.Id}, {run.ProjectId}, {run.AnalysisType}, {run.EngineName},
                 {run.EngineVersion}, {run.ConfigVersion}, {run.ConfigSnapshotJson},
                 {run.InputSnapshotJson}, {run.InputHash}, {(int)run.Status}, {run.ErrorCode},
                 {run.StartedAt}, {run.CompletedAt}, {run.IsCurrent}, {run.CreatedAt},
                 {run.UpdatedAt}, {run.CreatedBy});
            """);

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO AnalysisResults
                (Id, AnalysisRunId, Metric, Unit, ValuesJson, ClassificationSummaryJson,
                 IsEstimated, MethodProvenance, ThermalZonesJson, WarningsJson,
                 AssumptionsJson, CreatedAt, UpdatedAt, CreatedBy)
            VALUES
                ({result.Id}, {result.AnalysisRunId}, {result.Metric}, {result.Unit},
                 {result.ValuesJson}, {result.ClassificationSummaryJson}, {result.IsEstimated},
                 {result.MethodProvenance}, {result.ThermalZonesJson}, {result.WarningsJson},
                 {result.AssumptionsJson}, {result.CreatedAt}, {result.UpdatedAt},
                 {result.CreatedBy});
            """);
    }
}
