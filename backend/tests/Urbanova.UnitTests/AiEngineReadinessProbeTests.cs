using System.Net;
using System.Text;
using FluentAssertions;
using Urbanova.Application.AiEngine;
using Urbanova.Infrastructure.AiEngine;

namespace Urbanova.UnitTests;

/// <summary>
/// Readiness probe tests: exact relative route, exactly one X-Service-Key header, 200/401/503
/// parsing, ErrorBody fidelity (code, request_id, retryable), Retry-After capture, cancellation,
/// timeouts and malformed responses.
/// </summary>
public sealed class AiEngineReadinessProbeTests
{
    [Fact]
    public async Task GetReadinessAsync_UsesTheExactRelativeRouteAndSendsExactlyOneServiceKey()
    {
        var handler = new StubAiEngineHandler(
            _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(AiEngineFixtures.ReadRaw(AiEngineFixtures.ReadyFileName), Encoding.UTF8, "application/json") });
        var client = AiEngineProbeTestFactory.CreateClient(handler);

        var readiness = await client.GetReadinessAsync();

        handler.Requests.Should().ContainSingle();
        handler.Requests[0].RequestUri.Should().Be(new Uri("https://engine.test/internal/ready"));
        handler.Requests[0].Headers.GetValues("X-Service-Key")
            .Should().ContainSingle().Which.Should().Be(AiEngineProbeTestFactory.ServiceKey);
    }

    [Fact]
    public async Task GetReadinessAsync_ParsesTheReadyFixturePreservingAllChecks()
    {
        var handler = new StubAiEngineHandler(
            _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(AiEngineFixtures.ReadRaw(AiEngineFixtures.ReadyFileName)) });
        var client = AiEngineProbeTestFactory.CreateClient(handler);

        var readiness = await client.GetReadinessAsync();

        readiness.Status.Should().Be("ok");
        readiness.Checks.Should().NotBeNull("the upstream payload requires the checks map");
        readiness.Checks!.Keys.Should().Contain("tesseract", "config", "shape_model", "output_dir", "temp_disk", "ai_providers", "data_providers");
        readiness.Checks["tesseract"].Status.Should().Be("ok");
        readiness.Checks["tesseract"].Reason.Should().Be("Tesseract with Arabic and English");
        readiness.Checks["data_providers"].Reason.Should().Be("no data provider called yet");
    }

    [Fact]
    public async Task GetReadinessAsync_ParsesTheFinalS20FixtureIncludingTheAdditiveFilestoreCheck()
    {
        var finalReadyPath = Path.Combine(
            AppContext.BaseDirectory, "Fixtures/AiEngine/df668dd/examples/service/ready.json");
        var handler = new StubAiEngineHandler(
            _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(File.ReadAllText(finalReadyPath)) });
        var client = AiEngineProbeTestFactory.CreateClient(handler);

        var readiness = await client.GetReadinessAsync();

        readiness.Status.Should().Be("ok");
        readiness.Checks.Should().HaveCount(8, "the final S20 ready payload adds the filestore check");
        readiness.Checks!.Keys.Should().Contain(
            "tesseract", "config", "shape_model", "output_dir", "filestore",
            "temp_disk", "ai_providers", "data_providers");
        readiness.Checks["filestore"].Status.Should().Be("ok");
        readiness.Checks["filestore"].Reason.Should().Be("local: the local FileStore folder is writable");
    }

    [Fact]
    public async Task GetReadinessAsync_Returns401WithTheErrorBody()
    {
        var handler = new StubAiEngineHandler(
            _ => new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent(AiEngineFixtures.ReadRaw(AiEngineFixtures.Error401FileName)) });
        var client = AiEngineProbeTestFactory.CreateClient(handler);
        var act = () => client.GetReadinessAsync();

        var exception = await act.Should().ThrowAsync<AiEngineProbeException>();

        exception.Which.Kind.Should().Be(AiEngineProbeFailureKind.Unauthorised);
        var error = exception.Which.ErrorBody!.Error;
        error.Should().NotBeNull();
        error!.Code.Should().Be("unauthorised");
        error.Message.Should().Be("Missing or wrong X-Service-Key.");
        error.Retryable.Should().BeFalse();
    }

    [Fact]
    public async Task GetReadinessAsync_Returns503NotReadyPreservingErrorBodyAndRetryAfter()
    {
        var handler = new StubAiEngineHandler(request =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent(AiEngineFixtures.ReadRaw(AiEngineFixtures.Error503FileName)) };
            response.Headers.Add("Retry-After", "30");
            return response;
        });
        var client = AiEngineProbeTestFactory.CreateClient(handler);
        var act = () => client.GetReadinessAsync();

        var exception = await act.Should().ThrowAsync<AiEngineProbeException>();

        exception.Which.Kind.Should().Be(AiEngineProbeFailureKind.NotReady);
        exception.Which.RetryAfterSeconds.Should().Be(30, "the upstream sends Retry-After: 30 for not_ready");
        var error = exception.Which.ErrorBody!.Error;
        error.Should().NotBeNull();
        error!.Code.Should().Be("busy", "the fixture snapshot carries the upstream code");
        error.Retryable.Should().BeTrue();
        error.RequestId.Should().Be("example-request-id");
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("{\"error\": {}}")]
    [InlineData("{\"error\": {\"code\": \"busy\"}}")]
    [InlineData("[1,2]")]
    [InlineData("{\"status\": 42, \"checks\": {}}")]
    public async Task GetReadinessAsync_RejectsMalformedOrIncompatibleResponses(string body)
    {
        var handler = new StubAiEngineHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        var client = AiEngineProbeTestFactory.CreateClient(handler);
        var act = () => client.GetReadinessAsync();

        var exception = await act.Should().ThrowAsync<AiEngineProbeException>();

        exception.Which.Kind.Should().Be(AiEngineProbeFailureKind.MalformedResponse);
    }

    [Fact]
    public async Task GetReadinessAsync_RejectsInvalidCheckStatus()
    {
        var handler = new StubAiEngineHandler(
            _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"status\": \"ok\", \"checks\": {\"tesseract\": {\"status\": \"nonsense\"}}}") });
        var client = AiEngineProbeTestFactory.CreateClient(handler);
        var act = () => client.GetReadinessAsync();

        var exception = await act.Should().ThrowAsync<AiEngineProbeException>();

        exception.Which.Kind.Should().Be(AiEngineProbeFailureKind.MalformedResponse);
    }

    [Fact]
    public async Task GetReadinessAsync_TimeoutIsCategorizedDistinctlyFromCallerCancellation()
    {
        var handler = new StubAiEngineHandler(_ => throw new TaskCanceledException());
        var client = AiEngineProbeTestFactory.CreateClient(handler);
        var act = () => client.GetReadinessAsync();

        var exception = await act.Should().ThrowAsync<AiEngineProbeException>();

        exception.Which.Kind.Should().Be(AiEngineProbeFailureKind.Timeout);
    }

    [Fact]
    public async Task GetReadinessAsync_CallerCancellationStaysUnwrapped()
    {
        var handler = new StubAiEngineHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(AiEngineFixtures.ReadRaw(AiEngineFixtures.ReadyFileName)) });
        var client = AiEngineProbeTestFactory.CreateClient(handler);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var act = () => client.GetReadinessAsync(cancellation.Token);

        var exception = await act.Should().ThrowAsync<OperationCanceledException>();

        exception.Which.GetType().Should().NotBe(typeof(AiEngineProbeException),
            "caller cancellation stays unwrapped, not an AiEngineProbeException");
    }

    [Fact]
    public async Task GetReadinessAsync_UnexpectedStatusIsMalformedResponse()
    {
        var handler = new StubAiEngineHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var client = AiEngineProbeTestFactory.CreateClient(handler);
        var act = () => client.GetReadinessAsync();

        var exception = await act.Should().ThrowAsync<AiEngineProbeException>();

        exception.Which.Kind.Should().Be(AiEngineProbeFailureKind.MalformedResponse);
    }
}
