using System.Net;
using System.Text;
using FluentAssertions;
using Urbanova.Application.AiEngine;
using Urbanova.Infrastructure.AiEngine;

namespace Urbanova.UnitTests.AiEngine.E3;

/// <summary>E3 typed-client request serialization: route/POST/content-type, exactly one header, no mock, snake_case, size bound.</summary>
public sealed class AiAnalyseClientRequestTests
{
    [Fact]
    public async Task Posts_ExactRoute_ApplicationJson_ExactlyOneServiceKey_AndRequestId_NoMockScenario()
    {
        var handler = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.JsonResponse(E3Factories.MinimalResponseJson("req-1"))) };
        var client = E3TestSupport.Client(handler);

        await client.AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");

        handler.CallCount.Should().Be(1);
        var req = handler.LastRequest!;
        req.Method.Should().Be(HttpMethod.Post);
        req.RequestUri!.AbsolutePath.Should().Be("/internal/v2/analyse");
        req.RequestUri.ToString().Should().StartWith("https://engine.example.test");
        req.Content!.Headers.ContentType!.MediaType.Should().Be("application/json");

        req.Headers.GetValues("X-Service-Key").Should().ContainSingle().Which.Should().Be(E3TestSupport.ServiceKey);
        req.Headers.GetValues("X-Request-Id").Should().ContainSingle().Which.Should().Be("req-1");
        req.Headers.Contains("X-Mock-Scenario").Should().BeFalse();
        req.Headers.GetValues("X-Service-Key").Should().HaveCount(1, "exactly one service-key header");
        req.Headers.GetValues("X-Request-Id").Should().HaveCount(1, "exactly one request-correlation header");
    }

    [Fact]
    public async Task Serializes_ExactSnakeCase_Contract2_NoUnknownMembers()
    {
        var handler = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.JsonResponse(E3Factories.MinimalResponseJson("req-1"))) };
        var client = E3TestSupport.Client(handler);

        await client.AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");

        var body = Encoding.UTF8.GetString(handler.LastBody!);
        body.Should().Contain("\"job_id\"").And.Contain("\"tenant_id\"").And.Contain("\"output_prefix\"").And.Contain("\"request\"");
        body.Should().Contain("\"contract_version\":\"2.0\"").And.Contain("\"request_id\":\"req-1\"").And.Contain("\"objectives\"");
        body.Should().Contain("\"output_prefix\":\"tenants/example-tenant/jobs/6f1c1b2a-0000-4000-8000-000000000001\"");
        body.Should().NotContain("JobId").And.NotContain("TenantId").And.NotContain("X-Mock-Scenario");
        // strict re-parse of what was sent must succeed
        AiContract2Json.ParseRequest(handler.LastBody!).Should().NotBeNull();
    }

    [Fact]
    public async Task Correlation_Mismatch_RequestIdVsHeader_FailsBeforeTransport()
    {
        var handler = new RecordingHandler();
        var client = E3TestSupport.Client(handler);

        Func<Task> act = () => client.AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "different-req", CancellationToken.None);

        await act.Should().ThrowAsync<AiEngineAnalyseException>();
        handler.CallCount.Should().Be(0, "correlation validated before network");
    }

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("has/slash")]
    public async Task InvalidCorrelationId_FailsBeforeTransport(string requestId)
    {
        var handler = new RecordingHandler();
        var client = E3TestSupport.Client(handler);
        // build envelope whose nested request_id == (invalid) requestId
        var env = E3Factories.MinimalEnvelope(requestId);
        Func<Task> act = () => client.AnalyseAsync(env, requestId, CancellationToken.None);
        await act.Should().ThrowAsync<AiEngineAnalyseException>();
        handler.CallCount.Should().Be(0);
    }

    // ---------------- size boundaries ----------------

    [Fact]
    public async Task Request_ExactlyMaxBytes_Accepted_OneByteOver_RejectedBeforeNetwork()
    {
        // build a valid envelope; compute its serialized length; set max to exactly that.
        var env = E3Factories.MinimalEnvelope("req-1");
        var serialized = AiContract2Json.SerializeRequestToUtf8(env);
        var len = serialized.Length;

        // exactly max accepted
        var handlerAccept = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.JsonResponse(E3Factories.MinimalResponseJson("req-1"))) };
        var optsAccept = E3TestSupport.Options(); optsAccept.MaxAnalyseRequestBytes = len;
        var clientAccept = E3TestSupport.Client(handlerAccept, optsAccept);
        await clientAccept.AnalyseAsync(env, "req-1");
        handlerAccept.CallCount.Should().Be(1);
        handlerAccept.LastBody!.Length.Should().Be(len);

        // one byte over rejected before network send
        var handlerReject = new RecordingHandler();
        var optsReject = E3TestSupport.Options(); optsReject.MaxAnalyseRequestBytes = len - 1;
        var clientReject = E3TestSupport.Client(handlerReject, optsReject);
        Func<Task> act = () => clientReject.AnalyseAsync(env, "req-1");
        await act.Should().ThrowAsync<AiEngineAnalyseException>();
        handlerReject.CallCount.Should().Be(0, "over-limit rejected before transport");
    }

    // ---------------- no automatic retry ----------------

    [Fact]
    public async Task NoAutomaticRetry_SingleAttempt()
    {
        var handler = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.JsonResponse("{\"error\":{\"code\":\"internal\",\"message\":\"x\",\"retryable\":true,\"details\":[]}}", HttpStatusCode.InternalServerError)) };
        var client = E3TestSupport.Client(handler);

        Func<Task> act = () => client.AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");
        await act.Should().ThrowAsync<AiEngineAnalyseException>();

        handler.CallCount.Should().Be(1, "no automatic retry");
    }

    // ---------------- test-only mock scenario mechanism is NOT in production ----------------

    [Fact]
    public async Task UnknownScenario_NotSent_ProductionNeverSendsXMockScenario()
    {
        var handler = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.JsonResponse(E3Factories.MinimalResponseJson("req-1"))) };
        var client = E3TestSupport.Client(handler);
        await client.AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");
        handler.LastRequest!.Headers.Contains("X-Mock-Scenario").Should().BeFalse();
        // no production API surface exposes scenario injection
        typeof(AiEngineHttpAnalyseClient).GetProperties().Select(p => p.Name).Should().NotContain(n => n.Contains("Mock", StringComparison.OrdinalIgnoreCase));
    }
}
