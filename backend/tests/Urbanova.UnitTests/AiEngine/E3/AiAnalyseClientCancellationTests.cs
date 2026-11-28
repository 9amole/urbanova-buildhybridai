using System.Net;
using FluentAssertions;
using Urbanova.Application.AiEngine;

namespace Urbanova.UnitTests.AiEngine.E3;

/// <summary>E3 cancellation + timeout: caller cancellation unwrapped; timeout distinct; slow scenario; no retry; no second attempt.</summary>
public sealed class AiAnalyseClientCancellationTests
{
    [Fact]
    public async Task CallerCancellation_Unwrapped()
    {
        using var cts = new CancellationTokenSource();
        var handler = new RecordingHandler
        {
            Respond = async (_, _, token) =>
            {
                await Task.Delay(Timeout.Infinite, token); // slow; honors token
                return E3TestSupport.JsonResponse("{}");
            },
        };
        var client = E3TestSupport.Client(handler);

        var task = client.AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1", cts.Token);
        cts.CancelAfter(50);

        Func<Task> act = () => task;
        // caller cancellation rethrown unwrapped (not wrapped in AiEngineAnalyseException)
        await act.Should().ThrowAsync<OperationCanceledException>();
        (await TryGetAsync(task)).Should().NotBeOfType<AiEngineAnalyseException>();
    }

    [Fact]
    public async Task CallerCancellation_AlreadyCancelled_NoTransport()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var handler = new RecordingHandler();
        var client = E3TestSupport.Client(handler);

        Func<Task> act = () => client.AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1", cts.Token);
        await act.Should().ThrowAsync<OperationCanceledException>();
        handler.CallCount.Should().Be(0, "an already-cancelled call must not reach transport");
    }

    [Fact]
    public async Task Timeout_DistinctFromCallerCancellation_SlowScenario()
    {
        // official mock `slow` scenario equivalent: 5s delay; E3 client safety bound 1s -> timeout
        var handler = new RecordingHandler
        {
            Respond = async (_, _, token) =>
            {
                try { await Task.Delay(TimeSpan.FromSeconds(5), token); }
                catch (OperationCanceledException) { throw; }
                return E3TestSupport.JsonResponse(E3Factories.MinimalResponseJson("req-1"));
            },
        };
        var opts = E3TestSupport.Options(); opts.WorkRequestTimeoutSeconds = 1;
        var client = E3TestSupport.Client(handler, opts);

        Func<Task> act = () => client.AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1", CancellationToken.None);
        var ex = (await act.Should().ThrowAsync<AiEngineAnalyseException>()).Which;
        ex.Kind.Should().Be(AiEngineAnalyseFailureKind.Timeout, "timeout distinct from caller cancellation");
        handler.CallCount.Should().Be(1, "no second HTTP attempt");
    }

    [Fact]
    public async Task NoAutomaticRetry_OnTimeout()
    {
        var handler = new RecordingHandler { Respond = async (_, _, token) => { await Task.Delay(TimeSpan.FromSeconds(5), token); return E3TestSupport.JsonResponse("{}"); } };
        var opts = E3TestSupport.Options(); opts.WorkRequestTimeoutSeconds = 1;
        Func<Task> act = () => E3TestSupport.Client(handler, opts).AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");
        await act.Should().ThrowAsync<AiEngineAnalyseException>();
        handler.CallCount.Should().Be(1);
    }

    private static async Task<Exception?> TryGetAsync(Task task)
    {
        try { await task; return null; }
        catch (Exception e) { return e; }
    }
}
