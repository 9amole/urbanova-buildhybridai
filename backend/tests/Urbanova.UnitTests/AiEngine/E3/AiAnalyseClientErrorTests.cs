using System.Net;
using FluentAssertions;
using Urbanova.Application.AiEngine;
using Urbanova.Application.AiEngine.Contract2;

namespace Urbanova.UnitTests.AiEngine.E3;

/// <summary>E3 error policy: evidence-backed statuses + ErrorBody, Retry-After, mock-only marking, no live claims, no raw body, no retry.</summary>
public sealed class AiAnalyseClientErrorTests
{
    private static string ErrorJson(string code, string message = "msg", bool retryable = false, string? requestId = "req-1", string details = "[]")
        => "{\"error\":{\"code\":\"" + code + "\",\"message\":\"" + message + "\",\"retryable\":" + (retryable ? "true" : "false")
            + ",\"request_id\":" + (requestId is null ? "null" : "\"" + requestId + "\"") + ",\"details\":" + details + "}}";

    private async Task<AiEngineAnalyseException> RunAsync(HttpStatusCode status, string body, Action<HttpResponseMessage>? configure = null)
    {
        var handler = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.JsonResponse(body, status, configure)) };
        Func<Task> act = () => E3TestSupport.Client(handler).AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");
        return (await act.Should().ThrowAsync<AiEngineAnalyseException>()).Which;
    }

    [Theory]
    [InlineData(400, "bad_json", "BadJson")]
    [InlineData(401, "unauthorised", "Unauthorised")]
    [InlineData(404, "not_found", "NotFound")]
    [InlineData(413, "too_large", "TooLarge")]
    [InlineData(415, "unsupported_file", "UnsupportedFile")]
    [InlineData(422, "invalid_request", "InvalidRequestUpstream")]
    [InlineData(500, "internal", "Internal")]
    [InlineData(501, "not_implemented", "NotImplemented")]
    [InlineData(503, "not_ready", "NotReady")]
    public async Task EvidenceBackedStatuses_AndCodes_Mapped(int status, string code, string expectedName)
    {
        var ex = await RunAsync((HttpStatusCode)status, ErrorJson(code, retryable: status is 503 or 504));
        ex.Kind.ToString().Should().Be(expectedName);
        ex.HttpStatus.Should().Be(status);
        ex.ErrorBody.Should().NotBeNull();
        ex.ErrorBody!.Error.Code.Should().Be(code);
        ex.ErrorBody.Error.Message.Should().Be("msg");
        ex.ErrorBody.Error.RequestId.Should().Be("req-1");
    }

    [Fact]
    public async Task MockOnly_503_Busy_Marked()
    {
        var ex = await RunAsync(HttpStatusCode.ServiceUnavailable, ErrorJson("busy", "The engine is running its maximum number of analyses.", retryable: true), r => r.Headers.TryAddWithoutValidation("Retry-After", "30"));
        ex.Kind.Should().Be(AiEngineAnalyseFailureKind.BusyMockOnly);
        ex.MockOnly.Should().BeTrue("busy 503 is official-mock-only at pinned baseline");
        ex.LiveNotImplemented.Should().BeFalse();
        ex.RetryAfterSeconds.Should().Be(30);
        ex.ErrorBody!.Error.Retryable.Should().BeTrue();
    }

    [Fact]
    public async Task MockOnly_504_Deadline_Marked()
    {
        var ex = await RunAsync(HttpStatusCode.GatewayTimeout, ErrorJson("deadline", "The analysis did not finish within the 14-minute deadline and was stopped.", retryable: true), r => r.Headers.TryAddWithoutValidation("Retry-After", "60"));
        ex.Kind.Should().Be(AiEngineAnalyseFailureKind.DeadlineMockOnly);
        ex.MockOnly.Should().BeTrue("deadline 504 is official-mock-only at pinned baseline");
        ex.RetryAfterSeconds.Should().Be(60);
    }

    [Fact]
    public async Task LiveRoute501_NotImplemented_Marked()
    {
        var ex = await RunAsync(HttpStatusCode.NotImplemented, ErrorJson("not_implemented", "analyse is not available in live mode yet.", retryable: false));
        ex.Kind.Should().Be(AiEngineAnalyseFailureKind.NotImplemented);
        ex.LiveNotImplemented.Should().BeTrue("501 live-route-not-implemented at baseline");
        ex.MockOnly.Should().BeFalse();
    }

    [Fact]
    public async Task NotReady503_NotMockOnly()
    {
        var ex = await RunAsync(HttpStatusCode.ServiceUnavailable, ErrorJson("not_ready", "A required dependency of the engine is not working.", retryable: true), r => r.Headers.TryAddWithoutValidation("Retry-After", "30"));
        ex.Kind.Should().Be(AiEngineAnalyseFailureKind.NotReady);
        ex.MockOnly.Should().BeFalse();
        ex.RetryAfterSeconds.Should().Be(30);
    }

    [Fact]
    public async Task NoLiveMapping_For409JobRunning_And429RateLimited()
    {
        // upstream-listed codes, NOT implemented live at baseline; parsed + preserved; no live-support claim; no retry
        var jr = await RunAsync((HttpStatusCode)409, ErrorJson("job_running", retryable: false));
        jr.Kind.Should().Be(AiEngineAnalyseFailureKind.UpstreamError);
        jr.ErrorBody!.Error.Code.Should().Be("job_running");
        jr.MockOnly.Should().BeFalse();
        jr.LiveNotImplemented.Should().BeFalse();

        var rl = await RunAsync((HttpStatusCode)429, ErrorJson("rate_limited", retryable: true));
        rl.Kind.Should().Be(AiEngineAnalyseFailureKind.UpstreamError);
        rl.ErrorBody!.Error.Code.Should().Be("rate_limited");
    }

    // ---------------- Retry-After ----------------

    [Fact]
    public async Task RetryAfter_DeltaSeconds_Preserved_AndParsed()
    {
        var ex = await RunAsync(HttpStatusCode.ServiceUnavailable, ErrorJson("not_ready", retryable: true), r => r.Headers.TryAddWithoutValidation("Retry-After", "45"));
        ex.RetryAfterRaw.Should().Be("45");
        ex.RetryAfterSeconds.Should().Be(45);
    }

    [Theory]
    [InlineData("not-a-number")]
    [InlineData("Wed, 21 Oct 2015 07:28:00 GMT")] // HTTP-date form: raw preserved, not parsed as seconds
    [InlineData("-5")]
    [InlineData("+5")]
    [InlineData("1.5")]
    public async Task RetryAfter_Malformed_RawPreserved_SecondsNull(string raw)
    {
        var ex = await RunAsync(HttpStatusCode.ServiceUnavailable, ErrorJson("not_ready", retryable: true), r => r.Headers.TryAddWithoutValidation("Retry-After", raw));
        ex.RetryAfterRaw.Should().Be(raw);
        ex.RetryAfterSeconds.Should().BeNull();
    }

    [Fact]
    public async Task RetryAfter_Absent_Null() => (await RunAsync(HttpStatusCode.ServiceUnavailable, ErrorJson("not_ready", retryable: true))).RetryAfterRaw.Should().BeNull();

    // ---------------- error body details + request_id + retryable ----------------

    [Fact]
    public async Task ErrorBody_Details_AndRequestId_Preserved()
    {
        var details = """[{"loc":["request","site","latitude"],"msg":"Input should be less than or equal to 90"}]""";
        var ex = await RunAsync(HttpStatusCode.UnprocessableEntity, ErrorJson("invalid_request", "The request is not valid.", retryable: false, requestId: "req-1", details: details));
        ex.ErrorBody!.Error.Details.Should().HaveCount(1);
        ex.ErrorBody.Error.Details[0].Msg.Should().Be("Input should be less than or equal to 90");
        ex.ErrorBody.Error.Details[0].Loc.Should().HaveCount(3);
        ex.ErrorBody.Error.RequestId.Should().Be("req-1");
        ex.ErrorBody.Error.Retryable.Should().BeFalse();
    }

    [Fact]
    public async Task ErrorBody_RequestId_Preserved_WhenPresent_EvenMismatched()
    {
        // upstream error request_id preserved; never replaces .NET correlation; not required to match
        var ex = await RunAsync(HttpStatusCode.UnprocessableEntity, ErrorJson("invalid_request", requestId: "some-other-id"));
        ex.ErrorBody!.Error.RequestId.Should().Be("some-other-id");
    }

    [Fact]
    public async Task PinnedUpstreamErrorFixtures_Parse()
    {
        // shapes match upstream error.422/503/504; strict parse
        var h422 = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.JsonResponse(
            """{"error":{"code":"invalid_request","message":"The request is not valid.","details":[{"loc":["request","site","latitude"],"msg":"Input should be less than or equal to 90"}],"request_id":"example-request-id","retryable":false}}""", HttpStatusCode.UnprocessableEntity)) };
        Func<Task> a = () => E3TestSupport.Client(h422).AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");
        (await a.Should().ThrowAsync<AiEngineAnalyseException>()).Which.Kind.Should().Be(AiEngineAnalyseFailureKind.InvalidRequestUpstream);
    }

    // ---------------- strict error parsing + no raw body ----------------

    [Fact]
    public async Task MalformedErrorBody_Rejected_NoRawContent()
    {
        var handler = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.JsonResponse("not json at all SECRET-MARKER", HttpStatusCode.InternalServerError)) };
        Func<Task> act = () => E3TestSupport.Client(handler).AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");
        var ex = (await act.Should().ThrowAsync<AiEngineAnalyseException>()).Which;
        ex.Kind.Should().Be(AiEngineAnalyseFailureKind.MalformedResponse);
        ex.Message.Should().NotContain("SECRET-MARKER").And.NotContain("not json at all");
    }

    [Fact]
    public async Task UnknownErrorCode_Rejected()
    {
        var ex = await RunAsync(HttpStatusCode.InternalServerError, ErrorJson("made_up_code"));
        ex.Kind.Should().Be(AiEngineAnalyseFailureKind.MalformedResponse, "unknown upstream code rejected; no invented mapping");
    }

    [Fact]
    public async Task MissingRequiredErrorMember_Rejected()
    {
        var ex = await RunAsync(HttpStatusCode.InternalServerError, """{"error":{"code":"internal","message":"x"}}"""); // missing retryable
        ex.Kind.Should().Be(AiEngineAnalyseFailureKind.MalformedResponse);
    }

    [Fact]
    public async Task MissingErrorObject_Rejected()
    {
        var ex = await RunAsync(HttpStatusCode.InternalServerError, """{"not_error":{}}""");
        ex.Kind.Should().Be(AiEngineAnalyseFailureKind.MalformedResponse);
    }

    [Fact]
    public async Task MissingErrorDetailMsg_Rejected()
    {
        var ex = await RunAsync(HttpStatusCode.UnprocessableEntity, ErrorJson("invalid_request", details: """[{"loc":["request","site"]}]"""));
        ex.Kind.Should().Be(AiEngineAnalyseFailureKind.MalformedResponse);
    }

    [Fact]
    public async Task UnknownMemberInErrorBody_Tolerated_AsUpstream()
    {
        // upstream ErrorBody/ErrorInfo are not extra="forbid"; additive members are tolerated.
        var ex = await RunAsync(HttpStatusCode.InternalServerError, """{"error":{"code":"internal","message":"x","retryable":false,"extra":1}}""");
        ex.Kind.Should().Be(AiEngineAnalyseFailureKind.Internal);
        ex.ErrorBody!.Error.Code.Should().Be("internal");
    }

    [Fact]
    public async Task NoRawResponseBody_InException()
    {
        // upstream `message` field is preserved; the raw response body string is never retained
        const string marker = "RAW-BODY-MARKER-12345";
        var ex = await RunAsync(HttpStatusCode.InternalServerError, ErrorJson("internal", marker));
        ex.Message.Should().Be(marker, "upstream message is preserved");
        ex.ToString().Should().NotContain("\"error\"").And.NotContain("\"code\":\"internal\"").And.NotContain("\"retryable\"", "raw body not retained");
    }
}
