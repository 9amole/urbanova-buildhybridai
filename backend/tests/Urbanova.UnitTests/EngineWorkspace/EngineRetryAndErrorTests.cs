using FluentAssertions;
using Urbanova.Application.AiEngine;
using Urbanova.Application.AiEngine.Contract2;
using Urbanova.Application.EngineWorkspaces;
using Urbanova.Infrastructure.Analysis;

namespace Urbanova.UnitTests.EngineWorkspace;

public sealed class EngineRetryAndErrorTests
{
    private const long ShortRetryAfterSeconds = 7;
    private const long LongRetryAfterSeconds = 600; // above EngineRetryPolicy.MaxRetryAfter

    private readonly List<TimeSpan> _delays = [];

    private EngineRetryPolicy Policy() => new((d, _) => { _delays.Add(d); return Task.CompletedTask; });

    private static EngineCallException Http(int status, string? code = null, long? retryAfter = null) =>
        new($"HTTP {status}", status, code, retryAfter);

    private async Task<(int Calls, EngineWorkspaceException? Error)> RunAsync(params Exception?[] script)
    {
        var calls = 0;
        try
        {
            await Policy().ExecuteAsync((attempt, _) =>
            {
                calls++;
                var failure = attempt < script.Length ? script[attempt] : null;
                return failure is null ? Task.FromResult(1) : Task.FromException<int>(failure);
            }, CancellationToken.None);
            return (calls, null);
        }
        catch (EngineWorkspaceException exception)
        {
            return (calls, exception);
        }
    }

    // ------------------------------------------------------------------ retry policy

    [Theory]
    [InlineData(502)]
    [InlineData(503)]
    [InlineData(504)]
    public async Task Retries_5xx_gateway_codes_at_most_twice(int status)
    {
        var (calls, error) = await RunAsync(Http(status), Http(status), Http(status), Http(status));
        calls.Should().Be(1 + EngineRetryPolicy.MaxRetries);
        error.Should().NotBeNull();
        _delays.Should().HaveCount(EngineRetryPolicy.MaxRetries);
    }

    [Fact]
    public async Task Succeeds_on_the_last_allowed_attempt()
    {
        var (calls, error) = await RunAsync(Http(503), Http(503), null);
        calls.Should().Be(3);
        error.Should().BeNull();
    }

    [Theory]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(409)]
    [InlineData(413)]
    [InlineData(415)]
    [InlineData(422)]
    [InlineData(429)]
    [InlineData(500)]
    public async Task Never_retries_4xx_or_500(int status)
    {
        var (calls, error) = await RunAsync(Http(status));
        calls.Should().Be(1);
        error.Should().NotBeNull();
        _delays.Should().BeEmpty();
    }

    [Fact]
    public async Task Retries_a_network_timeout_but_not_a_refused_connection()
    {
        (await RunAsync(new EngineCallException("timeout", isTimeout: true), null)).Calls.Should().Be(2);
        (await RunAsync(new EngineCallException("refused", isNetwork: true), null)).Calls.Should().Be(1);
        (await RunAsync(new AiEngineAnalyseException(AiEngineAnalyseFailureKind.Timeout, "timeout"), null)).Calls.Should().Be(2);
        (await RunAsync(new AiEngineAnalyseException(AiEngineAnalyseFailureKind.Network, "refused"), null)).Calls.Should().Be(1);
    }

    [Fact]
    public async Task Honours_Retry_After_and_backs_off_without_it()
    {
        await RunAsync(Http(503, "busy", ShortRetryAfterSeconds), Http(502), null);
        _delays.Should().Equal(TimeSpan.FromSeconds(ShortRetryAfterSeconds), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Retry_After_at_the_cap_waits_and_above_it_answers_at_once()
    {
        var atCap = (long)EngineRetryPolicy.MaxRetryAfter.TotalSeconds;
        (await RunAsync(Http(503, "busy", atCap), null)).Calls.Should().Be(2);

        var (calls, error) = await RunAsync(Http(503, "busy", LongRetryAfterSeconds));
        calls.Should().Be(1);
        error!.Code.Should().Be(EngineErrorCodes.EngineBusy);
        error.RetryAfterSeconds.Should().Be(LongRetryAfterSeconds);
    }

    [Fact]
    public async Task Caller_cancellation_is_not_retried_or_wrapped()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var act = () => Policy().ExecuteAsync<int>((_, ct) => Task.FromCanceled<int>(ct), cts.Token);
        await act.Should().ThrowAsync<OperationCanceledException>();
        _delays.Should().BeEmpty();
    }

    // ------------------------------------------------------------------ error mapping

    [Theory]
    [InlineData(409, "job_running", EngineErrorCodes.JobRunning, 409)]
    [InlineData(429, "rate_limited", EngineErrorCodes.EngineBusy, 503)]
    [InlineData(502, null, EngineErrorCodes.EngineUnavailable, 503)]
    [InlineData(503, "busy", EngineErrorCodes.EngineBusy, 503)]
    [InlineData(503, "not_ready", EngineErrorCodes.EngineUnavailable, 503)]
    [InlineData(504, "deadline", EngineErrorCodes.EngineDeadline, 504)]
    [InlineData(422, "invalid_request", EngineErrorCodes.EngineRejected, 422)]
    [InlineData(415, "unsupported_file", EngineErrorCodes.EngineRejected, 422)]
    [InlineData(401, "unauthorised", EngineErrorCodes.EngineUnavailable, 502)]
    [InlineData(500, "internal", EngineErrorCodes.EngineUnavailable, 502)]
    public void Maps_engine_statuses_to_documented_codes(int status, string? engineCode, string code, int apiStatus)
    {
        var mapped = EngineErrorMapping.ToWorkspaceError(Http(status, engineCode));
        mapped.Code.Should().Be(code);
        mapped.Status.Should().Be(apiStatus);
    }

    [Fact]
    public void Busy_and_rate_limited_always_carry_a_Retry_After()
    {
        EngineErrorMapping.ToWorkspaceError(Http(503, "busy", ShortRetryAfterSeconds)).RetryAfterSeconds.Should().Be(ShortRetryAfterSeconds);
        EngineErrorMapping.ToWorkspaceError(Http(429)).RetryAfterSeconds.Should().BePositive();
    }

    [Fact]
    public void Engine_422_details_keep_the_loc_path()
    {
        var details = new List<AiContractErrorDetail>
        {
            new() { Loc = [Element("request"), Element("site"), Element("latitude")], Msg = "Input should be less than or equal to 90" },
        };
        var mapped = EngineErrorMapping.ToWorkspaceError(new EngineCallException("invalid", 422, "invalid_request", details: details));

        mapped.Details.Single().Loc.Select(l => l.GetString()).Should().Equal("request", "site", "latitude");
        mapped.EngineCode.Should().Be("invalid_request");
    }

    [Fact]
    public void Timeouts_and_unreachable_engine_map_to_deadline_and_unavailable()
    {
        EngineErrorMapping.ToWorkspaceError(new EngineCallException("t", isTimeout: true)).Code.Should().Be(EngineErrorCodes.EngineDeadline);
        EngineErrorMapping.ToWorkspaceError(new EngineCallException("n", isNetwork: true)).Code.Should().Be(EngineErrorCodes.EngineUnavailable);
        EngineErrorMapping.ToWorkspaceError(new AiEngineAnalyseException(AiEngineAnalyseFailureKind.MalformedResponse, "bad"))
            .Status.Should().Be(502);
    }

    private static System.Text.Json.JsonElement Element(string s) => System.Text.Json.JsonSerializer.SerializeToElement(s);
}
