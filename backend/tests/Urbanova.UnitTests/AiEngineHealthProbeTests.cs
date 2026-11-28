using System.Net;
using System.Text;
using FluentAssertions;
using Urbanova.Application.AiEngine;
using Urbanova.Infrastructure.AiEngine;

namespace Urbanova.UnitTests;

/// <summary>
/// Health probe tests: exact relative route, no key header, fixture parsing, cancellation,
/// malformed JSON, oversized bodies and unavailable-service failure.
/// </summary>
public sealed class AiEngineHealthProbeTests
{
    [Fact]
    public async Task GetHealthAsync_UsesTheExactRelativeRouteAndSendsNoServiceKey()
    {
        var handler = new StubAiEngineHandler(
            _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(AiEngineFixtures.ReadRaw(AiEngineFixtures.HealthFileName), Encoding.UTF8, "application/json") });
        var client = AiEngineProbeTestFactory.CreateClient(handler);

        var health = await client.GetHealthAsync();

        handler.Requests.Should().ContainSingle();
        handler.Requests[0].RequestUri.Should().Be(new Uri("https://engine.test/internal/health"));
        handler.Requests[0].Headers.Contains("X-Service-Key").Should().BeFalse("the health request is unauthenticated");
        handler.Requests[0].Headers.Contains("Authorization").Should().BeFalse();

        health.Status.Should().Be("ok");
        health.EngineVersion.Should().Be("1.1.0");
        health.ContractVersion.Should().Be("2.0");
        health.Mode.Should().Be("mock");
    }

    [Fact]
    public async Task GetHealthAsync_PreservesThePathBaseOfBaseUrl()
    {
        var handler = new StubAiEngineHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(AiEngineFixtures.ReadRaw(AiEngineFixtures.HealthFileName)) });
        var client = AiEngineProbeTestFactory.CreateClient(
            handler, new AiEngineServiceOptions { Enabled = true, BaseUrl = "https://engine.test/base", ServiceKey = AiEngineProbeTestFactory.ServiceKey });

        await client.GetHealthAsync();

        handler.Requests[0].RequestUri.Should().Be(new Uri("https://engine.test/base/internal/health"),
            "a configured path is the service path base and the probe route is appended to it");
    }

    [Fact]
    public async Task GetHealthAsync_RejectsMalformedJson()
    {
        var handler = new StubAiEngineHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{not json") });
        var client = AiEngineProbeTestFactory.CreateClient(handler);
        var act = () => client.GetHealthAsync();

        var exception = await act.Should().ThrowAsync<AiEngineProbeException>();

        exception.Which.Kind.Should().Be(AiEngineProbeFailureKind.MalformedResponse);
    }

    [Fact]
    public async Task GetHealthAsync_RejectsMissingRequiredFields()
    {
        var handler = new StubAiEngineHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") });
        var client = AiEngineProbeTestFactory.CreateClient(handler);
        var act = () => client.GetHealthAsync();

        var exception = await act.Should().ThrowAsync<AiEngineProbeException>();

        exception.Which.Kind.Should().Be(AiEngineProbeFailureKind.MalformedResponse);
    }

    [Fact]
    public async Task GetHealthAsync_AcceptsResponseExactlyAtMaxResponseBytes()
    {
        var body = AiEngineFixtures.ReadRaw(AiEngineFixtures.HealthFileName);
        var handler = new StubAiEngineHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        var client = AiEngineProbeTestFactory.CreateClient(handler, new AiEngineServiceOptions
        {
            Enabled = true,
            BaseUrl = "https://engine.test",
            ServiceKey = AiEngineProbeTestFactory.ServiceKey,
            MaxResponseBytes = Encoding.UTF8.GetByteCount(body),
        });
        var act = () => client.GetHealthAsync();

        var health = await act.Should().NotThrowAsync();

        health.Which.Status.Should().Be("ok");
    }

    [Fact]
    public async Task GetHealthAsync_RejectsResponseOneByteOverMaxResponseBytes()
    {
        var handler = new StubAiEngineHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(new string('x', 300)) });
        var client = AiEngineProbeTestFactory.CreateClient(handler, new AiEngineServiceOptions
        {
            Enabled = true,
            BaseUrl = "https://engine.test",
            ServiceKey = AiEngineProbeTestFactory.ServiceKey,
            MaxResponseBytes = 256,
        });
        var act = () => client.GetHealthAsync();

        var exception = await act.Should().ThrowAsync<AiEngineProbeException>();

        exception.Which.Kind.Should().Be(AiEngineProbeFailureKind.MalformedResponse);
    }

    [Fact]
    public async Task GetHealthAsync_RejectsOversizedBody()
    {
        var handler = new StubAiEngineHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("this-body-is-way-longer-than-the-limit") });
        var client = AiEngineProbeTestFactory.CreateClient(
            handler, new AiEngineServiceOptions { Enabled = true, BaseUrl = "https://engine.test", ServiceKey = AiEngineProbeTestFactory.ServiceKey, MaxResponseBytes = 8 });
        var act = () => client.GetHealthAsync();

        var exception = await act.Should().ThrowAsync<AiEngineProbeException>();

        exception.Which.Kind.Should().Be(AiEngineProbeFailureKind.MalformedResponse, "oversized bodies are rejected as malformed responses");
    }

    [Fact]
    public async Task GetHealthAsync_UnavailableServiceReturnsNetworkFailure()
    {
        var handler = new StubAiEngineHandler(_ => throw new HttpRequestException("connection refused"));
        var client = AiEngineProbeTestFactory.CreateClient(handler);
        var act = () => client.GetHealthAsync();

        var exception = await act.Should().ThrowAsync<AiEngineProbeException>();

        exception.Which.Kind.Should().Be(AiEngineProbeFailureKind.Network);
    }

    [Fact]
    public async Task GetHealthAsync_TimeoutIsCategorized()
    {
        var handler = new StubAiEngineHandler(_ => throw new TaskCanceledException());
        var client = AiEngineProbeTestFactory.CreateClient(handler);
        var act = () => client.GetHealthAsync();

        var exception = await act.Should().ThrowAsync<AiEngineProbeException>();

        exception.Which.Kind.Should().Be(AiEngineProbeFailureKind.Timeout);
    }

    [Fact]
    public async Task GetHealthAsync_CancellationReachesTheHttpPipeline()
    {
        var handler = new StubAiEngineHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(AiEngineFixtures.ReadRaw(AiEngineFixtures.HealthFileName)) });
        var client = AiEngineProbeTestFactory.CreateClient(handler);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var act = () => client.GetHealthAsync(cancellation.Token);

        var exception = await act.Should().ThrowAsync<OperationCanceledException>();

        exception.Which.GetType().Should().NotBe(typeof(AiEngineProbeException),
            "caller cancellation stays unwrapped, not an AiEngineProbeException");
    }
}
