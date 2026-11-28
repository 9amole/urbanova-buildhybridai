using System.Data.Common;
using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// PR2 LOW-1 regression: a resend that read a pending account before a concurrent verification
/// must re-check the authoritative row inside its transaction. The gate below parks the resend
/// exactly between its pre-transaction read and the in-transaction account check, so the
/// verification is guaranteed to commit first — the race is coordinated, not timing-dependent.
/// </summary>
public sealed class EmailOtpResendRaceTests : EmailOtpTestBase
{
    private const string NeutralMessage =
        "If this account requires verification, a new code has been sent.";

    private readonly ResendAccountReadGate _gate = new();

    protected override Action<IServiceCollection>? ConfigureTestServices => services =>
        // EF Core composes multiple AddDbContext configuration actions, so this adds the
        // test-only interceptor to the already-configured test context.
        services.AddDbContext<AppDbContext>(options => options.AddInterceptors(_gate));

    [Fact]
    public async Task ResendThatReadAPendingAccountBeforeVerification_IssuesNothingAfterIt()
    {
        var email = UniqueEmail("resend-vs-verify");
        var (linkToken, otp) = await RegisterAndCaptureAsync(email);
        var identity = await IdentityAsync(email);

        // Move the registration challenge past the cooldown: without the account-state gate the
        // resend would then be allowed to issue a second challenge/email, so this test fails if
        // the gate is removed. (The code still verifies: 61 s is inside the 10-minute lifetime.)
        await AgeLatestChallengeAsync(identity.Id, TimeSpan.FromSeconds(61));

        var challengesBefore = await CountChallengesAsync(identity.Id);
        var emailsBefore = Email.Snapshot().Count(m => m.To == email);

        // Starts the resend: its pre-transaction lookup sees the pending account, the delegate
        // opens its transaction and then parks before the AspNetUsers re-check.
        var resendTask = ResendAsync(email);
        await _gate.Entered.WaitAsync(TimeSpan.FromSeconds(15));

        // No account lock is held yet, so verification commits the pending -> verified flip.
        using (var verify = await VerifyOtpAsync(email, otp))
            verify.StatusCode.Should().Be(HttpStatusCode.OK);

        _gate.Release();

        using var resend = await resendTask;
        resend.StatusCode.Should().Be(HttpStatusCode.Accepted,
            "the suppressed resend still answers with the neutral 202");
        using (var doc = JsonDocument.Parse(await resend.Content.ReadAsStringAsync()))
            doc.RootElement.GetProperty("message").GetString().Should().Be(NeutralMessage);

        var after = await IdentityAsync(email);
        after.RequiresEmailVerification.Should().BeFalse();
        after.EmailConfirmed.Should().BeTrue();

        await Task.Delay(300); // let any (incorrectly) enqueued message reach the sink
        Email.Snapshot().Count(m => m.To == email).Should().Be(emailsBefore,
            "a verified account must not receive a post-verification OTP");
        (await CountChallengesAsync(identity.Id)).Should().Be(challengesBefore,
            "the suppressed resend must not invalidate or insert a challenge");
        (await CountChallengesAsync(identity.Id, openOnly: true)).Should().Be(0,
            "verification closed the original challenge and nothing re-opened one");

        using var link = await VerifyLinkAsync(linkToken);
        link.StatusCode.Should().Be(HttpStatusCode.BadRequest,
            "the link was consumed by the successful OTP verification");
    }

    private async Task<int> CountChallengesAsync(Guid userId, bool openOnly = false)
    {
        await using var db = NewDbContext();
        var query = db.EmailOtpChallenges.Where(c => c.UserId == userId);
        if (openOnly)
            query = query.Where(c => c.ConsumedAt == null && c.InvalidatedAt == null);
        return await query.CountAsync();
    }
}

/// <summary>
/// Pauses the first resend account-state query — identified by its UPDLOCK/HOLDLOCK read of
/// AspNetUsers, which no other path issues — until the test releases it. Registered only by the
/// race test's host.
/// </summary>
internal sealed class ResendAccountReadGate : DbCommandInterceptor
{
    private readonly TaskCompletionSource _entered =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _release =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _paused;

    public Task Entered => _entered.Task;

    public void Release() => _release.TrySetResult();

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        if (command.CommandText.Contains("AspNetUsers", StringComparison.Ordinal)
            && command.CommandText.Contains("UPDLOCK", StringComparison.Ordinal)
            && Interlocked.CompareExchange(ref _paused, 1, 0) == 0)
        {
            _entered.TrySetResult();
            await _release.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
        }

        return result;
    }
}
