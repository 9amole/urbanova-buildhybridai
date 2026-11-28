using System.Net;
using System.Text;
using Urbanova.Application.AiEngine;
using Urbanova.Application.AiEngine.Contract2;
using Urbanova.Infrastructure.AiEngine;

namespace Urbanova.UnitTests.AiEngine.E3;

/// <summary>Shared E3 test scaffolding: in-memory handler (no production mock scenario), client factory, pinned fixture access.</summary>
internal static class E3TestSupport
{
    public const string ServiceKey = "0123456789abcdef0123456789abcdef"; // 32 chars, synthetic, not a real secret
    public const string BaseUrl = "https://engine.example.test";
    public const string Tenant = "example-tenant";
    public const string SampleSiteJob = "6f1c1b2a-0000-4000-8000-000000000001";
    public const string Nc01Job = "6f1c1b2a-0000-4000-8000-000000000002";
    public const string SampleSiteRequestId = "example-synthetic-site";
    public const string Nc01RequestId = "example-nc01";

    public const string RequestSampleSite = "Fixtures/AiEngine/8d42852/Contract/examples/service/analyse.request.sample_site.json";
    public const string RequestNc01 = "Fixtures/AiEngine/8d42852/Contract/examples/service/analyse.request.nc01.json";
    public const string RequestInvalid = "Fixtures/AiEngine/8d42852/Contract/examples/service/analyse.request.invalid.json";
    public const string ResponseSampleSite = "Fixtures/AiEngine/8d42852/Contract/examples/service/analyse.response.sample_site.json";
    public const string ResponseNc01 = "Fixtures/AiEngine/8d42852/Contract/examples/service/analyse.response.nc01.json";

    public static string ReadFixture(string relativePath)
    {
        var path = Path.Combine(AppContext.BaseDirectory, relativePath);
        return File.ReadAllText(path);
    }

    public static byte[] ReadFixtureBytes(string relativePath) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, relativePath));

    public static AiEngineServiceOptions Options() => new()
    {
        Enabled = true,
        BaseUrl = BaseUrl,
        ServiceKey = ServiceKey,
        WorkRequestTimeoutSeconds = 30,
        MaxAnalyseRequestBytes = 8 * 1024 * 1024,
        MaxAnalyseResponseBytes = 8 * 1024 * 1024,
    };

    public static AiEngineHttpAnalyseClient Client(HttpMessageHandler handler, AiEngineServiceOptions? options = null)
        => new(new HttpClient(handler), Microsoft.Extensions.Options.Options.Create(options ?? Options()),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<AiEngineHttpAnalyseClient>.Instance);

    public static HttpResponseMessage JsonResponse(string body, HttpStatusCode status = HttpStatusCode.OK, Action<HttpResponseMessage>? configure = null)
    {
        var response = new HttpResponseMessage(status)
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body)),
        };
        response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        configure?.Invoke(response);
        return response;
    }

    public static HttpResponseMessage BytesResponse(byte[] body, HttpStatusCode status = HttpStatusCode.OK, bool chunked = false, Action<HttpResponseMessage>? configure = null)
    {
        var response = new HttpResponseMessage(status) { Content = new ByteArrayContent(body) };
        response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        if (chunked)
        {
            response.Headers.TransferEncodingChunked = true;
            response.Content.Headers.ContentLength = null;
        }

        configure?.Invoke(response);
        return response;
    }

    // ---- mapping-input construction from pinned upstream request (explicit; not returning a deserialized pinned request) ----

    public static AiAnalyseMappingInput MappingInputFromPinnedRequest(string requestFixturePath, string tenant, Guid jobId, string requestId)
    {
        var envelopeJson = ReadFixture(requestFixturePath);
        using var doc = System.Text.Json.JsonDocument.Parse(envelopeJson);
        var root = doc.RootElement;

        var request = System.Text.Json.JsonSerializer.Deserialize<AiContractAnalysisRequest>(
            root.GetProperty("request").GetRawText(), Urbanova.Infrastructure.AiEngine.AiContract2Json.StrictRequestOptions)!;

        return new AiAnalyseMappingInput
        {
            TenantId = tenant,
            JobId = jobId,
            RequestId = requestId,
            Site = request.Site,
            Objectives = request.Objectives,
            Designs = request.Designs,
            Rules = request.Rules,
            Rates = request.Rates,
            Settings = request.Settings,
            Compare = request.Compare,
        };
    }
}
