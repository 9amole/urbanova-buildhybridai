using System.Data.Common;
using System.Net;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Urbanova.IntegrationTests;

/// <summary>
/// PR3 transaction rollback proof. A test-only EF interceptor fails the real reset request at
/// four sensitive stages after the corresponding SQL has executed (or, for the refresh step,
/// just before it), then the test verifies that the password, reset token, refresh tokens and
/// account state are exactly as before and that the same token can be retried successfully.
/// </summary>
public sealed class PasswordResetTransactionFaultTests : PasswordResetTestBase
{
    private readonly ResetFaultInterceptor _fault = new();

    protected override Action<IServiceCollection>? ConfigureTestServices => services =>
        TestApp.ReRegisterAppDbContext(services, TestApp.ExclusiveTestDatabase, _fault);

    [Theory]
    [InlineData(ResetFaultPoint.AfterPasswordRemoval)]
    [InlineData(ResetFaultPoint.AfterPasswordAddition)]
    [InlineData(ResetFaultPoint.BeforeRefreshRevocation)]
    [InlineData(ResetFaultPoint.BeforeCommit)]
    public async Task InjectedFailure_RollsBackPasswordTokenRefreshAndAccountState(
        ResetFaultPoint point)
    {
        var email = UniqueEmail($"reset-fault-{point}");
        var registration = await RegisterLegacyAndReadAsync(email);
        var token = await ForgotAndCaptureTokenAsync(email);
        var before = await ReadStateAsync(email, token, registration.RefreshToken);
        var mailsBefore = Email.Snapshot().Count(m => m.To == email && IsResetMail(m));
        mailsBefore.Should().Be(1);

        _fault.Arm(point);
        HttpResponseMessage failed;
        try
        {
            failed = await ResetAsync(token);
        }
        finally
        {
            _fault.Disarm();
        }

        using (failed)
        {
            // Identity/EF may wrap an interceptor failure as a controlled 400 or surface a
            // 500; either way the request must not report success and must not leak secrets.
            failed.IsSuccessStatusCode.Should().BeFalse(
                "an injected transaction fault must never be reported as success");
            ((int)failed.StatusCode).Should().BeGreaterThanOrEqualTo(400);
            var body = await failed.Content.ReadAsStringAsync();
            body.Should().NotContain(token)
                .And.NotContain(NewPassword)
                .And.NotContain(OldPassword);
        }

        await Email.AssertNoMessageArrivesAsync(
            m => m.To == email && IsResetMail(m), mailsBefore);

        var after = await ReadStateAsync(email, token, registration.RefreshToken);
        AssertUnchanged(before, after);

        using (var oldLogin = await LoginWithAsync(email, OldPassword))
            oldLogin.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var newLogin = await LoginWithAsync(email, NewPassword))
            newLogin.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // The token was never consumed, so retrying without the injected fault completes.
        using (var retry = await ResetAsync(token))
            retry.StatusCode.Should().Be(HttpStatusCode.OK);

        using (var newLogin = await LoginWithAsync(email, NewPassword))
            newLogin.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var oldLogin = await LoginWithAsync(email, OldPassword))
            oldLogin.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private async Task<ResetState> ReadStateAsync(
        string email, string token, string refreshToken)
    {
        await using var db = NewDbContext();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Email == email);
        var tokenHash = TokenService.HashPasswordResetToken(token);
        var storedToken = await db.PasswordResetTokens.AsNoTracking()
            .SingleAsync(t => t.TokenHash == tokenHash);
        var refreshHash = TokenService.HashRefreshToken(refreshToken);
        var refresh = await db.RefreshTokens.AsNoTracking()
            .SingleAsync(r => r.TokenHash == refreshHash);

        return new ResetState(
            user.Id,
            storedToken.ConsumedAt,
            storedToken.InvalidatedAt,
            storedToken.UpdatedAt,
            refresh.RevokedAt,
            refresh.UpdatedAt,
            user.EmailConfirmed,
            user.RequiresEmailVerification,
            user.LockoutEnd,
            user.AccessFailedCount,
            user.LockoutEnabled,
            user.PasswordHash);
    }

    private static void AssertUnchanged(ResetState before, ResetState after)
    {
        after.UserId.Should().Be(before.UserId);
        after.TokenConsumedAt.Should().BeNull();
        after.TokenInvalidatedAt.Should().BeNull();
        after.TokenUpdatedAt.Should().Be(before.TokenUpdatedAt);
        after.RefreshRevokedAt.Should().BeNull();
        after.RefreshUpdatedAt.Should().Be(before.RefreshUpdatedAt);
        after.EmailConfirmed.Should().Be(before.EmailConfirmed);
        after.RequiresEmailVerification.Should().Be(before.RequiresEmailVerification);
        after.LockoutEnd.Should().Be(before.LockoutEnd);
        after.AccessFailedCount.Should().Be(before.AccessFailedCount);
        after.LockoutEnabled.Should().Be(before.LockoutEnabled);
        (after.PasswordHash == before.PasswordHash).Should().BeTrue(
            "the original password hash must survive every injected transaction boundary");
    }

    private sealed record ResetState(
        Guid UserId,
        DateTimeOffset? TokenConsumedAt,
        DateTimeOffset? TokenInvalidatedAt,
        DateTimeOffset TokenUpdatedAt,
        DateTimeOffset? RefreshRevokedAt,
        DateTimeOffset RefreshUpdatedAt,
        bool EmailConfirmed,
        bool RequiresEmailVerification,
        DateTimeOffset? LockoutEnd,
        int AccessFailedCount,
        bool LockoutEnabled,
        string? PasswordHash);
}

public enum ResetFaultPoint
{
    AfterPasswordRemoval,
    AfterPasswordAddition,
    BeforeRefreshRevocation,
    BeforeCommit,
}

/// <summary>
/// Test-only failure injection. It recognises the Identity password-hash update by the
/// PasswordHash parameter (null for removal, non-null for addition), fails before the refresh
/// update for the third stage, and fails at the transaction commit after the refresh update
/// has executed for the fourth stage.
/// </summary>
internal sealed class ResetFaultInterceptor : DbCommandInterceptor, IDbTransactionInterceptor
{
    private readonly object _gate = new();
    private ResetFaultPoint? _fault;
    private int _refreshUpdated;

    public void Arm(ResetFaultPoint point)
    {
        lock (_gate)
        {
            _fault = point;
            _refreshUpdated = 0;
        }
    }

    public void Disarm()
    {
        lock (_gate)
        {
            _fault = null;
        }
    }

    private ResetFaultPoint? Current
    {
        get
        {
            lock (_gate)
                return _fault;
        }
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (Current == ResetFaultPoint.BeforeRefreshRevocation
            && IsRefreshUpdate(command.CommandText))
        {
            throw new InjectedResetTransactionException(
                "Injected reset transaction failure before refresh-token revocation.");
        }

        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken cancellationToken = default)
    {
        // Identity emits the password update with OUTPUT 1, so it executes as a reader,
        // not as a non-query. This runs after the SQL has executed but before the
        // UserManager call (and the surrounding transaction) can complete.
        ThrowIfPasswordUpdateFault(command);
        return base.ReaderExecutedAsync(command, eventData, result, cancellationToken);
    }

    public override ValueTask<int> NonQueryExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        var fault = Current;
        ThrowIfPasswordUpdateFault(command);
        if (fault == ResetFaultPoint.BeforeCommit && IsRefreshUpdate(command.CommandText))
            Interlocked.Exchange(ref _refreshUpdated, 1);

        return base.NonQueryExecutedAsync(command, eventData, result, cancellationToken);
    }

    public ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        if (Current == ResetFaultPoint.BeforeCommit
            && Volatile.Read(ref _refreshUpdated) != 0)
        {
            throw new InjectedResetTransactionException(
                "Injected reset transaction failure before commit.");
        }

        return ValueTask.FromResult(result);
    }

    private static bool IsIdentityUpdate(string commandText) =>
        commandText.Contains("UPDATE [AspNetUsers]", StringComparison.OrdinalIgnoreCase);

    private static bool IsRefreshUpdate(string commandText) =>
        commandText.Contains("[RefreshTokens]", StringComparison.OrdinalIgnoreCase)
        && commandText.Contains("UPDATE", StringComparison.OrdinalIgnoreCase);

    private void ThrowIfPasswordUpdateFault(DbCommand command)
    {
        var fault = Current;
        if (fault is not (ResetFaultPoint.AfterPasswordRemoval or ResetFaultPoint.AfterPasswordAddition)
            || !IsIdentityUpdate(command.CommandText)
            || !TryGetPasswordHashIsNull(command, out var passwordHashIsNull))
        {
            return;
        }

        if (fault == ResetFaultPoint.AfterPasswordRemoval && passwordHashIsNull)
        {
            throw new InjectedResetTransactionException(
                "Injected reset transaction failure after password removal.");
        }

        if (fault == ResetFaultPoint.AfterPasswordAddition && !passwordHashIsNull)
        {
            throw new InjectedResetTransactionException(
                "Injected reset transaction failure after password addition.");
        }
    }

    private static bool TryGetPasswordHashIsNull(DbCommand command, out bool isNull)
    {
        var match = Regex.Match(
            command.CommandText,
            @"\[PasswordHash\]\s*=\s*(@[\w]+)",
            RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            isNull = false;
            return false;
        }

        var parameter = command.Parameters[match.Groups[1].Value];
        isNull = parameter.Value is null or DBNull;
        return true;
    }
}

internal sealed class InjectedResetTransactionException(string message) : Exception(message);
