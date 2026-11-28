using System.Net;
using System.Text;
using FluentAssertions;
using Urbanova.Application.AiEngine;
using Urbanova.Application.AiEngine.Contract2;

namespace Urbanova.UnitTests.AiEngine.E3;

/// <summary>E3 response parsing: pinned fixtures, required fields, status, correlation, files, timings, additive, size bounds, malformed.</summary>
public sealed class AiAnalyseClientResponseTests
{
    [Fact]
    public async Task Pinned_SampleSite_Response_Parses_AllRequiredSections_AndFileMetadata()
    {
        var env = E3Factories.MinimalEnvelope(E3TestSupport.SampleSiteRequestId, jobId: E3TestSupport.SampleSiteJob);
        // use a pinned request for full fidelity
        using var doc = System.Text.Json.JsonDocument.Parse(E3TestSupport.ReadFixture(E3TestSupport.RequestSampleSite));
        var request = System.Text.Json.JsonSerializer.Deserialize<AiContractAnalysisRequest>(
            doc.RootElement.GetProperty("request").GetRawText(), Urbanova.Infrastructure.AiEngine.AiContract2Json.StrictRequestOptions)!;
        var pinnedEnv = new AiAnalyseEnvelope
        {
            JobId = E3TestSupport.SampleSiteJob,
            TenantId = E3TestSupport.Tenant,
            OutputPrefix = $"tenants/{E3TestSupport.Tenant}/jobs/{E3TestSupport.SampleSiteJob}",
            Request = request,
        };

        var handler = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.BytesResponse(E3TestSupport.ReadFixtureBytes(E3TestSupport.ResponseSampleSite))) };
        var client = E3TestSupport.Client(handler);

        var result = await client.AnalyseAsync(pinnedEnv, E3TestSupport.SampleSiteRequestId);

        result.ContractVersion.Should().Be("2.0");
        result.JobId.Should().Be(E3TestSupport.SampleSiteJob);
        result.Result.ContractVersion.Should().Be("2.0");
        result.Result.EngineVersion.Should().NotBeNullOrEmpty();
        result.Result.AnalysisVersion.Should().NotBeNullOrEmpty();
        result.Result.RequestId.Should().Be(E3TestSupport.SampleSiteRequestId);
        result.Result.InputFingerprint.Should().NotBeNullOrEmpty();
        result.Result.GeneratedAt.Should().NotBeNullOrEmpty();
        result.Result.UsageContext.Should().Be(AiContractUsageContext.NonCommercialEvaluation);
        result.Result.Status.Should().Be(AiContractAnalysisStatus.PartiallySucceeded);
        result.Result.Designs.Should().NotBeEmpty();
        result.Result.Datasets.Should().NotBeEmpty();
        result.Result.ProviderRequests.Should().NotBeNull();
        result.Result.Comparison.HasValue.Should().BeTrue();

        // raw scientific sections remain readable after the JsonDocument is disposed (verbatim preservation)
        result.Result.Designs[0].GetProperty("design_id").GetString().Should().NotBeNullOrEmpty();
        result.Result.Datasets[0].GetProperty("id").GetString().Should().NotBeNullOrEmpty();
        result.Result.Comparison!.Value.GetProperty("baseline_id").GetString().Should().NotBeNullOrEmpty();
        result.Result.Warnings.Should().NotBeNull();
        result.Result.Limitations.Should().NotBeEmpty();
        result.Files.Should().NotBeEmpty();
        result.Files[0].Path.Should().NotBeNullOrEmpty();
        result.Files[0].MediaType.Should().NotBeNullOrEmpty();
        result.Files[0].Bytes.Should().BeGreaterThanOrEqualTo(0);
        result.Files[0].Sha256.Length.Should().Be(64);
        result.Timings.TotalS.Should().BeGreaterThanOrEqualTo(0);
        result.Timings.Modules.Should().NotBeNull();
    }

    [Fact]
    public async Task Pinned_Nc01_LargeResponse_Parses_WithinDefaultLimit()
    {
        var nc01Size = E3TestSupport.ReadFixtureBytes(E3TestSupport.ResponseNc01).Length;
        nc01Size.Should().Be(3_129_919, "pinned NC-01 response size evidence");

        using var doc = System.Text.Json.JsonDocument.Parse(E3TestSupport.ReadFixture(E3TestSupport.RequestNc01));
        var request = System.Text.Json.JsonSerializer.Deserialize<AiContractAnalysisRequest>(
            doc.RootElement.GetProperty("request").GetRawText(), Urbanova.Infrastructure.AiEngine.AiContract2Json.StrictRequestOptions)!;
        var env = new AiAnalyseEnvelope
        {
            JobId = E3TestSupport.Nc01Job,
            TenantId = E3TestSupport.Tenant,
            OutputPrefix = $"tenants/{E3TestSupport.Tenant}/jobs/{E3TestSupport.Nc01Job}",
            Request = request,
        };

        var handler = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.BytesResponse(E3TestSupport.ReadFixtureBytes(E3TestSupport.ResponseNc01))) };
        var client = E3TestSupport.Client(handler); // default 8 MiB limit via Options(); pinned harness uses 8MiB

        var result = await client.AnalyseAsync(env, E3TestSupport.Nc01RequestId);

        result.Result.RequestId.Should().Be(E3TestSupport.Nc01RequestId);
        result.Result.Designs.Should().HaveCount(2);
        result.JobId.Should().Be(E3TestSupport.Nc01Job);

        // evidence-backed default: above pinned NC-01 size with headroom
        new Urbanova.Application.AiEngine.AiEngineServiceOptions().MaxAnalyseResponseBytes
            .Should().BeGreaterThan(nc01Size);
    }

    [Fact]
    public async Task Status_Preserved_Succeeded_PartiallySucceeded_Failed()
    {
        foreach (var (wire, expected) in new[]
        {
            ("succeeded", AiContractAnalysisStatus.Succeeded),
            ("partially_succeeded", AiContractAnalysisStatus.PartiallySucceeded),
            ("failed", AiContractAnalysisStatus.Failed),
        })
        {
            var json = E3Factories.MinimalResponseJson("req-1").Replace("\"status\": \"succeeded\"", $"\"status\": \"{wire}\"");
            var handler = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.JsonResponse(json)) };
            var result = await E3TestSupport.Client(handler).AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");
            result.Result.Status.Should().Be(expected);
        }
    }

    [Fact]
    public async Task RequestId_Mismatch_FailsClosed()
    {
        var json = E3Factories.MinimalResponseJson("different-id");
        var handler = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.JsonResponse(json)) };
        Func<Task> act = () => E3TestSupport.Client(handler).AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");
        (await act.Should().ThrowAsync<AiEngineAnalyseException>()).Which.Kind.Should().Be(AiEngineAnalyseFailureKind.CorrelationMismatch);
    }

    [Fact]
    public async Task NoRequestIdFromResponse_ReplacesCorrelation()
    {
        // upstream echoes; a response request_id can never become our correlation
        var json = E3Factories.MinimalResponseJson("attacker-id");
        var handler = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.JsonResponse(json, configure: r => r.Headers.TryAddWithoutValidation("X-Request-Id", "attacker-id"))) };
        Func<Task> act = () => E3TestSupport.Client(handler).AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");
        await act.Should().ThrowAsync<AiEngineAnalyseException>();
    }

    [Fact]
    public async Task EchoedXRequestId_HeaderMismatch_FailsClosed()
    {
        var json = E3Factories.MinimalResponseJson("req-1");
        var handler = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.JsonResponse(json, configure: r => r.Headers.TryAddWithoutValidation("X-Request-Id", "nope"))) };
        Func<Task> act = () => E3TestSupport.Client(handler).AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");
        (await act.Should().ThrowAsync<AiEngineAnalyseException>()).Which.Kind.Should().Be(AiEngineAnalyseFailureKind.CorrelationMismatch);
    }

    [Fact]
    public async Task UnsupportedContractVersion_Rejected()
    {
        var json = E3Factories.MinimalResponseJson("req-1").Replace("\"contract_version\": \"2.0\"", "\"contract_version\": \"9.9\"");
        var handler = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.JsonResponse(json)) };
        Func<Task> act = () => E3TestSupport.Client(handler).AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");
        (await act.Should().ThrowAsync<AiEngineAnalyseException>()).Which.Kind.Should().Be(AiEngineAnalyseFailureKind.MalformedResponse);
    }

    [Fact]
    public async Task MalformedJson_Rejected_NoRawBody()
    {
        var handler = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.JsonResponse("{ definitely not json")) };
        Func<Task> act = () => E3TestSupport.Client(handler).AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");
        var ex = (await act.Should().ThrowAsync<AiEngineAnalyseException>()).Which;
        ex.Message.Should().NotContain("definitely not json");
    }

    [Fact]
    public async Task MissingRequiredSection_Rejected()
    {
        var doc = System.Text.Json.Nodes.JsonNode.Parse(E3Factories.MinimalResponseJson("req-1"))!;
        doc["result"]!.AsObject().Remove("limitations");
        var handler = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.JsonResponse(doc.ToJsonString())) };
        Func<Task> act = () => E3TestSupport.Client(handler).AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");
        await act.Should().ThrowAsync<AiEngineAnalyseException>();
    }

    [Fact]
    public async Task AdditiveFields_PreservedOrTolerated()
    {
        var json = E3Factories.MinimalResponseJson("req-1").Replace("\"timings\": {", "\"timings\": { \"extra\": 1,").Replace("\"total_s\": 1.0,", "\"total_s\": 1.0, \"unknown\": true,");
        // note: Timings is strict upstream... additive on result envelope only
        var json2 = E3Factories.MinimalResponseJson("req-1").Replace("\"files\": [],", "\"files\": [], \"new_field\": 42,");
        var handler = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.JsonResponse(json2)) };
        Func<Task> act = () => E3TestSupport.Client(handler).AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1"); await act.Should().NotThrowAsync();
    }

    // ---------------- response size bounds ----------------

    [Fact]
    public async Task Response_ContentLengthAboveMax_RejectedBeforeBodyConsumption()
    {
        var handler = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.BytesResponse(Encoding.UTF8.GetBytes(E3Factories.MinimalResponseJson("req-1")), configure: r => r.Content!.Headers.ContentLength = 999_999_999)) };
        var opts = E3TestSupport.Options(); opts.MaxAnalyseResponseBytes = 1000;
        Func<Task> act = () => E3TestSupport.Client(handler, opts).AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");
        (await act.Should().ThrowAsync<AiEngineAnalyseException>()).Which.Kind.Should().Be(AiEngineAnalyseFailureKind.MalformedResponse);
    }

    [Fact]
    public async Task Response_MissingContentLength_StillCappedStreaming()
    {
        // no Content-Length; chunked; over max
        var big = BuildPaddedResponse("req-1", 5000);
        var handler = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.BytesResponse(Encoding.UTF8.GetBytes(big), chunked: true)) };
        var opts = E3TestSupport.Options(); opts.MaxAnalyseResponseBytes = 1000;
        Func<Task> act = () => E3TestSupport.Client(handler, opts).AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");
        var ex = (await act.Should().ThrowAsync<AiEngineAnalyseException>()).Which;
        ex.Kind.Should().Be(AiEngineAnalyseFailureKind.MalformedResponse);
        ex.Message.Should().NotContain(big.Substring(0, 50), "oversized body not included");
    }

    [Fact]
    public async Task Response_ChunkedExactlyMaximum_Accepted_WhereValid()
    {
        var body = BuildPaddedResponse("req-1", 0);
        var bytes = Encoding.UTF8.GetBytes(body);
        var max = bytes.Length;

        var handler = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.BytesResponse(bytes, chunked: true)) };
        var opts = E3TestSupport.Options(); opts.MaxAnalyseResponseBytes = max;
        var result = await E3TestSupport.Client(handler, opts).AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");
        result.Result.RequestId.Should().Be("req-1");

        // maximum plus one rejected
        var handler2 = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.BytesResponse(AppendByte(bytes, (byte)' '), chunked: true)) };
        var opts2 = E3TestSupport.Options(); opts2.MaxAnalyseResponseBytes = max;
        Func<Task> act = () => E3TestSupport.Client(handler2, opts2).AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");
        await act.Should().ThrowAsync<AiEngineAnalyseException>();
    }

    [Fact]
    public async Task Response_ExactlyMax_Accepted_MaxPlusOne_Rejected()
    {
        var body = BuildPaddedResponse("req-1", 0);
        var bytes = Encoding.UTF8.GetBytes(body);
        var max = bytes.Length;

        var ok = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.BytesResponse(bytes)) };
        var o1 = E3TestSupport.Options(); o1.MaxAnalyseResponseBytes = max;
        Func<Task> okAct = () => E3TestSupport.Client(ok, o1).AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1"); await okAct.Should().NotThrowAsync();

        var over = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.BytesResponse(AppendByte(bytes, (byte)' '))) };
        var o2 = E3TestSupport.Options(); o2.MaxAnalyseResponseBytes = max;
        Func<Task> act = () => E3TestSupport.Client(over, o2).AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");
        await act.Should().ThrowAsync<AiEngineAnalyseException>();
    }

    [Fact]
    public async Task ErrorResponse_SubjectToSameResponseCap_OversizedErrorBody_FailsSafely()
    {
        // huge error body over cap
        var hugeError = "{\"error\":{\"code\":\"internal\",\"message\":\"" + new string('x', 5000) + "\",\"retryable\":false,\"details\":[]}}";
        var handler = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.JsonResponse(hugeError, HttpStatusCode.InternalServerError)) };
        var opts = E3TestSupport.Options(); opts.MaxAnalyseResponseBytes = 1000;
        Func<Task> act = () => E3TestSupport.Client(handler, opts).AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");
        var ex = (await act.Should().ThrowAsync<AiEngineAnalyseException>()).Which;
        ex.Message.Should().NotContain(new string('x', 100));
    }

    // ---------------- helpers ----------------

    private static byte[] AppendByte(byte[] b, byte x) { var r = new byte[b.Length + 1]; Array.Copy(b, r, b.Length); r[^1] = x; return r; }

    private static string BuildPaddedResponse(string requestId, int padSpaces)
    {
        var json = E3Factories.MinimalResponseJson(requestId);
        return json + new string(' ', padSpaces); // trailing whitespace keeps JSON valid while adjusting byte length
    }
}
