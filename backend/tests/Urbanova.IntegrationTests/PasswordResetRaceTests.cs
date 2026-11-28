using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Application.Auth;

namespace Urbanova.IntegrationTests;

/// <summary>
/// PR3 reset-versus-forgot ordering. The first request is paused immediately before its
/// transaction commit, so it holds the account lock with all writes staged. The second real
/// HTTP request starts while the first is still in flight; releasing the commit forces a
/// deterministic first-committer ordering without arbitrary sleeps or production hooks.
/// </summary>
public sealed class PasswordResetRaceTests : PasswordResetTestBase
{
    private readonly CommitPauseInterceptor _gate = new();

    protected override Action<IServiceCollection>? ConfigureTestServices => services =>
        TestApp.ReRegisterAppDbContext(services, TestApp.ExclusiveTestDatabase, _gate);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ResetAndForgot_CoordinatedAtCommit_LeaveOnlySafeOutcomes(bool resetFirst)
    {
        var email = UniqueEmail(resetFirst ? "race-reset-first" : "race-forgot-first");
        var registration = await RegisterLegacyAndReadAsync(email);
        using var preResetLogin = await LoginWithAsync(email, OldPassword);
        preResetLogin.StatusCode.Should().Be(HttpStatusCode.OK);
        var preResetSession = (await preResetLogin.Content.ReadFromJsonAsync<AuthResponse>())!;
        var oldToken = await ForgotAndCaptureTokenAsync(email);
        var identity = await IdentityAsync(email);
        await AgeLatestResetTokenAsync(identity.Id, TimeSpan.FromSeconds(61));

        var mailsBefore = Email.Snapshot().Count(m => m.To == email && IsResetMail(m));
        mailsBefore.Should().Be(1);

        try
        {
            _gate.ArmCommitPause();
            var first = resetFirst ? ResetAsync(oldToken) : ForgotAsync(email);
            await _gate.WaitUntilCommitPausedAsync(TimeSpan.FromSeconds(15));

            var readersBeforeSecond = _gate.ReaderCount;
            var second = resetFirst ? ForgotAsync(email) : ResetAsync(oldToken);
            await _gate.WaitForReaderCountAsync(readersBeforeSecond + 1, TimeSpan.FromSeconds(15));
            _gate.ReleaseCommit();

            var responses = await Task.WhenAll(first, second);
            using var resetResponse = resetFirst ? responses[0] : responses[1];
            using var forgotResponse = resetFirst ? responses[1] : responses[0];

            var resetBody = await resetResponse.Content.ReadAsStringAsync();
            var forgotBody = await forgotResponse.Content.ReadAsStringAsync();
            resetBody.Should().NotContain(oldToken)
                .And.NotContain(NewPassword)
                .And.NotContain(OldPassword);
            forgotBody.Should().NotContain(oldToken)
                .And.NotContain(NewPassword)
                .And.NotContain(OldPassword);

            forgotResponse.StatusCode.Should().Be(HttpStatusCode.Accepted);
            await AssertNeutralForgotAsync(forgotResponse);
            if (resetFirst)
                resetResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            else
                await AssertResetInvalidAsync(resetResponse);

            var messages = await Email.WaitForMessageCountAsync(
                m => m.To == email && IsResetMail(m), mailsBefore + 1);
            messages.Should().HaveCount(2, "only the forgot request sends a reset email");
            var replacement = TestEmailSink.ExtractPasswordResetToken(messages.Last());
            replacement.Should().NotBe(oldToken);

            await using var db = NewDbContext();
            var rows = await db.PasswordResetTokens.AsNoTracking()
                .Where(t => t.UserId == identity.Id)
                .ToListAsync();
            rows.Should().HaveCount(2);
            rows.Count(t => t.ConsumedAt is null && t.InvalidatedAt is null)
                .Should().Be(1, "the replacement is the only open token");

            var oldRow = rows.Single(t =>
                t.TokenHash == TokenService.HashPasswordResetToken(oldToken));
            var newRow = rows.Single(t =>
                t.TokenHash == TokenService.HashPasswordResetToken(replacement));
            newRow.ConsumedAt.Should().BeNull();
            newRow.InvalidatedAt.Should().BeNull();
            if (resetFirst)
            {
                oldRow.ConsumedAt.Should().NotBeNull();
                oldRow.InvalidatedAt.Should().BeNull();
            }
            else
            {
                oldRow.InvalidatedAt.Should().NotBeNull();
                oldRow.ConsumedAt.Should().BeNull();
            }

            var preResetRefreshHashes = new[]
            {
                TokenService.HashRefreshToken(registration.RefreshToken),
                TokenService.HashRefreshToken(preResetSession.RefreshToken),
            };
            var refreshRows = await db.RefreshTokens.AsNoTracking()
                .Where(r => preResetRefreshHashes.Contains(r.TokenHash))
                .ToListAsync();
            refreshRows.Should().HaveCount(2, "two real sessions existed before the race");
            if (resetFirst)
                refreshRows.Should().OnlyContain(r => r.RevokedAt != null);
            else
                refreshRows.Should().OnlyContain(r => r.RevokedAt == null);

            using var oldLogin = await LoginWithAsync(email, OldPassword);
            using var newLogin = await LoginWithAsync(email, NewPassword);
            if (resetFirst)
            {
                oldLogin.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
                newLogin.StatusCode.Should().Be(HttpStatusCode.OK);
            }
            else
            {
                oldLogin.StatusCode.Should().Be(HttpStatusCode.OK);
                newLogin.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            }
        }
        finally
        {
            _gate.ReleaseCommit();
            _gate.Disarm();
        }
    }
}

/// <summary>
/// Test-only gate: pauses the first transaction commit that has staged a forgot token insert
/// or a reset refresh-token revocation. It also counts reader commands so the test can wait
/// until the second HTTP request has actually reached the database.
/// </summary>
internal sealed class CommitPauseInterceptor : DbCommandInterceptor, IDbTransactionInterceptor
{
    private int _readerCount;
    private int _pauseOnCommit;
    private int _sawTokenInsert;
    private int _sawRefreshUpdate;
    private TaskCompletionSource _paused = NewTcs();
    private TaskCompletionSource _release = NewTcs();

    public int ReaderCount => Volatile.Read(ref _readerCount);

    public void ArmCommitPause()
    {
        Interlocked.Exchange(ref _readerCount, 0);
        Interlocked.Exchange(ref _sawTokenInsert, 0);
        Interlocked.Exchange(ref _sawRefreshUpdate, 0);
        Interlocked.Exchange(ref _pauseOnCommit, 1);
        _paused = NewTcs();
        _release = NewTcs();
    }

    public Task WaitUntilCommitPausedAsync(TimeSpan timeout) => _paused.Task.WaitAsync(timeout);

    public async Task WaitForReaderCountAsync(int count, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (ReaderCount < count)
        {
            if (DateTime.UtcNow >= deadline)
                throw new TimeoutException(
                    $"Expected at least {count} reader commands; observed {ReaderCount}.");
            await Task.Delay(10);
        }
    }

    public void ReleaseCommit() => _release.TrySetResult();

    public void Disarm()
    {
        Interlocked.Exchange(ref _pauseOnCommit, 0);
        _release.TrySetResult();
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _readerCount);
        MarkTokenInsert(command.CommandText);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        MarkTokenInsert(command.CommandText);
        if (IsRefreshUpdate(command.CommandText))
            Interlocked.Exchange(ref _sawRefreshUpdate, 1);
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }

    public async ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _pauseOnCommit) != 0
            && (Volatile.Read(ref _sawTokenInsert) != 0
                || Volatile.Read(ref _sawRefreshUpdate) != 0))
        {
            Interlocked.Exchange(ref _pauseOnCommit, 0);
            _paused.TrySetResult();
            await _release.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
        }

        return result;
    }

    private void MarkTokenInsert(string commandText)
    {
        if (commandText.Contains("INSERT INTO [PasswordResetTokens]", StringComparison.OrdinalIgnoreCase))
            Interlocked.Exchange(ref _sawTokenInsert, 1);
    }

    private static bool IsRefreshUpdate(string commandText) =>
        commandText.Contains("[RefreshTokens]", StringComparison.OrdinalIgnoreCase)
        && commandText.Contains("UPDATE", StringComparison.OrdinalIgnoreCase);

    private static TaskCompletionSource NewTcs() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}
