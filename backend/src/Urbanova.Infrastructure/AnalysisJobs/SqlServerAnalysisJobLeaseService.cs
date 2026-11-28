using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Urbanova.Application.AnalysisJobs;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.Infrastructure.AnalysisJobs;

/// <summary>
/// SQL Server lease authority for durable analysis jobs. Every operation is one atomic statement
/// that uses database UTC (<c>SYSUTCDATETIME</c>) and fences on the exact owner/attempt, so
/// separate processes cannot execute or renew the same attempt concurrently.
/// <para>
/// Claiming uses <c>UPDLOCK, READPAST, READCOMMITTEDLOCK, ROWLOCK</c>: the update lock claims the
/// selected rows, <c>READPAST</c> skips rows another claim currently owns instead of blocking,
/// and <c>READCOMMITTEDLOCK</c> keeps the decision correct when the database has read-committed
/// snapshot isolation enabled. The <c>OUTPUT</c> order is not guaranteed, so the service sorts
/// the returned rows by <c>CreatedAt</c> then id before exposing them.
/// </para>
/// </summary>
public sealed class SqlServerAnalysisJobLeaseService(AppDbContext db) : IAnalysisJobLeaseService
{
    private const string ClaimSql = """
        DECLARE @now datetimeoffset(7) =
            TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00');

        ;WITH Claimable AS
        (
            SELECT TOP (@batchSize)
                j.[Id],
                j.[Status],
                j.[CreatedAt],
                j.[LeaseOwner],
                j.[LeaseExpiresAt],
                j.[AttemptCount],
                j.[LastAttemptStartedAt],
                j.[UpdatedAt]
            FROM [AnalysisJobs] AS j WITH (UPDLOCK, READPAST, READCOMMITTEDLOCK, ROWLOCK)
            WHERE j.[ActiveIdempotencyKey] IS NOT NULL
              AND (
                    j.[Status] = 0
                    OR (
                        j.[Status] = 1
                        AND (
                            j.[LeaseExpiresAt] IS NULL
                            OR j.[LeaseExpiresAt] <= @now
                        )
                    )
                  )
            ORDER BY j.[CreatedAt], j.[Id]
        )
        UPDATE Claimable
        SET [Status] = 1,
            [LeaseOwner] = @workerId,
            [LeaseExpiresAt] = DATEADD(SECOND, @leaseSeconds, @now),
            [AttemptCount] = [AttemptCount] + 1,
            [LastAttemptStartedAt] = @now,
            [UpdatedAt] = @now
        OUTPUT
            inserted.[Id],
            inserted.[AttemptCount],
            inserted.[LeaseExpiresAt],
            inserted.[CreatedAt];
        """;

    private const string RenewSql = """
        DECLARE @now datetimeoffset(7) =
            TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00');

        UPDATE [AnalysisJobs]
        SET [LeaseExpiresAt] = DATEADD(SECOND, @leaseSeconds, @now),
            [UpdatedAt] = @now
        WHERE [Id] = @jobId
          AND [Status] = 1
          AND [ActiveIdempotencyKey] IS NOT NULL
          AND [LeaseOwner] = @workerId
          AND [AttemptCount] = @attemptCount
          AND [LeaseExpiresAt] IS NOT NULL
          AND [LeaseExpiresAt] > @now;
        """;

    private const string ReleaseSql = """
        DECLARE @now datetimeoffset(7) =
            TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00');

        UPDATE [AnalysisJobs]
        SET [Status] = 0,
            [LeaseOwner] = NULL,
            [LeaseExpiresAt] = NULL,
            [UpdatedAt] = @now
        WHERE [Id] = @jobId
          AND [Status] = 1
          AND [ActiveIdempotencyKey] IS NOT NULL
          AND [LeaseOwner] = @workerId
          AND [AttemptCount] = @attemptCount
          AND [LeaseExpiresAt] IS NOT NULL
          AND [LeaseExpiresAt] > @now;
        """;

    public async Task<IReadOnlyList<ClaimedAnalysisJob>> ClaimAsync(
        Guid workerId,
        int batchSize,
        int leaseDurationSeconds,
        CancellationToken cancellationToken)
    {
        EnsureClaimArguments(workerId, batchSize, leaseDurationSeconds);

        var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = CreateCommand(
            connection,
            ClaimSql,
            ("@workerId", DbType.Guid, workerId),
            ("@batchSize", DbType.Int32, batchSize),
            ("@leaseSeconds", DbType.Int32, leaseDurationSeconds));

        var claimed = new List<ClaimRow>(batchSize);

        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                claimed.Add(new ClaimRow(
                    reader.GetGuid(0),
                    reader.GetInt32(1),
                    reader.GetFieldValue<DateTimeOffset>(2),
                    reader.GetFieldValue<DateTimeOffset>(3)));
            }
        }

        return claimed
            .OrderBy(row => row.CreatedAt)
            .ThenBy(row => row.JobId)
            .Select(row => new ClaimedAnalysisJob(row.JobId, row.AttemptCount, row.LeaseExpiresAt))
            .ToArray();
    }

    public Task<bool> RenewAsync(
        Guid jobId,
        Guid workerId,
        int attemptCount,
        int leaseDurationSeconds,
        CancellationToken cancellationToken)
    {
        EnsureFenceArguments(jobId, workerId, attemptCount);
        EnsureLeaseDuration(leaseDurationSeconds);

        return ExecuteFencedUpdateAsync(
            RenewSql,
            cancellationToken,
            ("@jobId", DbType.Guid, jobId),
            ("@workerId", DbType.Guid, workerId),
            ("@attemptCount", DbType.Int32, attemptCount),
            ("@leaseSeconds", DbType.Int32, leaseDurationSeconds));
    }

    public Task<bool> ReleaseAsync(
        Guid jobId,
        Guid workerId,
        int attemptCount,
        CancellationToken cancellationToken)
    {
        EnsureFenceArguments(jobId, workerId, attemptCount);

        return ExecuteFencedUpdateAsync(
            ReleaseSql,
            cancellationToken,
            ("@jobId", DbType.Guid, jobId),
            ("@workerId", DbType.Guid, workerId),
            ("@attemptCount", DbType.Int32, attemptCount));
    }

    private async Task<bool> ExecuteFencedUpdateAsync(
        string sql,
        CancellationToken cancellationToken,
        params (string Name, DbType Type, object Value)[] parameters)
    {
        var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = CreateCommand(connection, sql, parameters);

        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    private async Task<DbConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await db.Database.OpenConnectionAsync(cancellationToken);
        }

        return connection;
    }

    private static DbCommand CreateCommand(
        DbConnection connection,
        string sql,
        params (string Name, DbType Type, object Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;

        foreach (var (name, type, value) in parameters)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.DbType = type;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }

        return command;
    }

    private static void EnsureClaimArguments(
        Guid workerId,
        int batchSize,
        int leaseDurationSeconds)
    {
        if (workerId == Guid.Empty)
            throw new ArgumentException("A lease claim requires a non-empty worker id.", nameof(workerId));
        if (batchSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(batchSize), "Batch size must be greater than zero.");

        EnsureLeaseDuration(leaseDurationSeconds);
    }

    private static void EnsureFenceArguments(Guid jobId, Guid workerId, int attemptCount)
    {
        if (jobId == Guid.Empty)
            throw new ArgumentException("A lease operation requires a non-empty job id.", nameof(jobId));
        if (workerId == Guid.Empty)
            throw new ArgumentException("A lease operation requires a non-empty worker id.", nameof(workerId));
        if (attemptCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(attemptCount), "Attempt count must be positive.");
    }

    private static void EnsureLeaseDuration(int leaseDurationSeconds)
    {
        if (leaseDurationSeconds <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(leaseDurationSeconds),
                "Lease duration must be greater than zero.");
        }
    }

    private sealed record ClaimRow(
        Guid JobId,
        int AttemptCount,
        DateTimeOffset LeaseExpiresAt,
        DateTimeOffset CreatedAt);
}
