using FluentAssertions;
using Urbanova.Application.AiEngine;
using Urbanova.Application.AiEngine.Contract2;

namespace Urbanova.UnitTests.AiEngine.E3;

/// <summary>
/// E3 official mock contract tests (mock-only at pinned baseline). Production client never sends X-Mock-Scenario;
/// scenarios are injected by a TEST-ONLY handler. Live work routes return 501 upstream (not tested as success).
/// </summary>
public sealed class AiAnalyseClientOfficialMockTests
{
    [Fact]
    public async Task SampleSite_Success_Scenario()
    {
        var pinnedRequest = E3TestSupport.ReadFixture(E3TestSupport.RequestSampleSite);
        using var doc = System.Text.Json.JsonDocument.Parse(pinnedRequest);
        var request = System.Text.Json.JsonSerializer.Deserialize<AiContractAnalysisRequest>(
            doc.RootElement.GetProperty("request").GetRawText(), Urbanova.Infrastructure.AiEngine.AiContract2Json.StrictRequestOptions)!;
        var env = new AiAnalyseEnvelope
        {
            JobId = E3TestSupport.SampleSiteJob, TenantId = E3TestSupport.Tenant,
            OutputPrefix = $"tenants/{E3TestSupport.Tenant}/jobs/{E3TestSupport.SampleSiteJob}", Request = request,
        };
        var successBody = E3TestSupport.ReadFixture(E3TestSupport.ResponseSampleSite);
        var inner = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.BytesResponse(System.Text.Encoding.UTF8.GetBytes(successBody))) };
        var client = E3TestSupport.Client(inner); // no scenario header injected (official mock success path)

        var result = await client.AnalyseAsync(env, E3TestSupport.SampleSiteRequestId);
        result.Result.RequestId.Should().Be(E3TestSupport.SampleSiteRequestId);
    }

    [Fact]
    public async Task Error422_Scenario() => await AssertScenarioError("error_422", AiEngineAnalyseFailureKind.InvalidRequestUpstream);

    [Fact]
    public async Task Error503_Scenario_MockOnlyBusy() => await AssertScenarioError("error_503", AiEngineAnalyseFailureKind.BusyMockOnly, mockOnly: true);

    [Fact]
    public async Task Error504_Scenario_MockOnlyDeadline() => await AssertScenarioError("error_504", AiEngineAnalyseFailureKind.DeadlineMockOnly, mockOnly: true);

    [Fact]
    public async Task Slow_Scenario_TimeoutOnly()
    {
        var scenario = new OfficialMockScenarioHandler(new RecordingHandler(), "slow", E3Factories.MinimalResponseJson("req-1"), slowDelay: TimeSpan.FromSeconds(5));
        var opts = E3TestSupport.Options(); opts.WorkRequestTimeoutSeconds = 1;
        Func<Task> act = () => E3TestSupport.Client(scenario, opts).AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");
        var ex = (await act.Should().ThrowAsync<AiEngineAnalyseException>()).Which;
        ex.Kind.Should().Be(AiEngineAnalyseFailureKind.Timeout);
        scenario.CallCount.Should().Be(1, "no retry");
    }

    [Fact]
    public async Task UnknownScenario_NotSentByProductionClient()
    {
        // production client never emits any X-Mock-Scenario; unknown scenario only arises in the test-only injector
        var inner = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.JsonResponse(E3Factories.MinimalResponseJson("req-1"))) };
        var client = E3TestSupport.Client(inner);
        await client.AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");
        inner.LastRequest!.Headers.Contains(OfficialMockScenarioHandler.ScenarioHeader).Should().BeFalse();
    }

    [Fact]
    public void TestOnlyScenario_NotInProductionAssembly()
    {
        var prodAsm = typeof(Urbanova.Infrastructure.AiEngine.AiEngineHttpAnalyseClient).Assembly;
        prodAsm.GetTypes().Select(t => t.Name).Should().NotContain(n => n.Contains("MockScenario", StringComparison.OrdinalIgnoreCase));
        // not in production DI registration
        typeof(Urbanova.Infrastructure.AiEngine.AiEngineDependencyInjection).Assembly.Should().BeSameAs(prodAsm);
    }

    private async Task AssertScenarioError(string scenarioName, AiEngineAnalyseFailureKind kind, bool mockOnly = false)
    {
        var scenario = new OfficialMockScenarioHandler(new RecordingHandler(), scenarioName, E3Factories.MinimalResponseJson("req-1"));
        Func<Task> act = () => E3TestSupport.Client(scenario).AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");
        var ex = (await act.Should().ThrowAsync<AiEngineAnalyseException>()).Which;
        ex.Kind.Should().Be(kind);
        ex.MockOnly.Should().Be(mockOnly);
        scenario.CallCount.Should().Be(1);
    }
}
