using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Urbanova.Application.AiEngine.Contract2;
using Urbanova.Application.AiEngine.Results;
using Urbanova.Infrastructure.AiEngine;
using Urbanova.UnitTests.AiEngine.E3;

namespace Urbanova.UnitTests.AiEngine.E4;

/// <summary>
/// E4 test scaffolding. Pinned fixtures are always parsed through the E3 strict path; JSON mutations are performed on
/// an in-memory copy and never written back to the pinned E2 fixtures.
/// </summary>
internal static class E4TestSupport
{
    public static readonly Guid SampleSiteJob = Guid.Parse(E3TestSupport.SampleSiteJob);
    public static readonly Guid Nc01Job = Guid.Parse(E3TestSupport.Nc01Job);

    public static AiResultNormalizationContext Context(
        string requestId = E3TestSupport.SampleSiteRequestId,
        Guid? jobId = null,
        string? expectedFingerprint = null,
        string? expectedOutputPrefix = null)
        => new()
        {
            ExpectedTenantId = E3TestSupport.Tenant,
            ExpectedJobId = jobId ?? SampleSiteJob,
            ExpectedRequestId = requestId,
            ExpectedInputFingerprint = expectedFingerprint,
            ExpectedOutputPrefix = expectedOutputPrefix,
        };

    public static AiContractAnalyseResponse ParseSampleSite()
        => Parse(E3TestSupport.ResponseSampleSite, E3TestSupport.SampleSiteRequestId, E3TestSupport.SampleSiteJob);

    public static AiContractAnalyseResponse ParseNc01()
        => Parse(E3TestSupport.ResponseNc01, E3TestSupport.Nc01RequestId, E3TestSupport.Nc01Job);

    public static AiContractAnalyseResponse Parse(string relativePath, string requestId, string jobId)
        => AiContract2Json.ParseAnalyseResponse(E3TestSupport.ReadFixtureBytes(relativePath), requestId, jobId);

    public static AiContractAnalyseResponse Parse(byte[] utf8Json, string requestId, string jobId)
        => AiContract2Json.ParseAnalyseResponse(utf8Json, requestId, jobId);

    public static AiNormalizedAnalysisResult NormalizeSampleSite() => AiResultNormalizer.Normalize(ParseSampleSite(), Context());

    public static AiNormalizedAnalysisResult NormalizeNc01() => AiResultNormalizer.Normalize(ParseNc01(), Context(E3TestSupport.Nc01RequestId, Nc01Job));

    /// <summary>Mutates an in-memory copy of a pinned fixture and returns strict-parseable UTF-8 bytes.</summary>
    public static byte[] MutateFixture(string relativePath, Action<JsonNode> mutate)
    {
        var node = JsonNode.Parse(E3TestSupport.ReadFixture(relativePath))!;
        mutate(node);
        return Encoding.UTF8.GetBytes(node.ToJsonString());
    }

    public static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    public static AiContractAnalyseResponse Response(
        AiContractAnalysisStatus status = AiContractAnalysisStatus.Succeeded,
        List<JsonElement>? designs = null,
        List<JsonElement>? datasets = null,
        List<JsonElement>? providerRequests = null,
        JsonElement? comparison = null,
        List<string>? warnings = null,
        List<string>? limitations = null,
        List<AiContractOutputFile>? files = null,
        AiContractTimings? timings = null,
        string jobId = E3TestSupport.SampleSiteJob,
        string contractVersion = AiContract2.ContractVersion,
        string resultContractVersion = AiContract2.ContractVersion,
        string requestId = E3TestSupport.SampleSiteRequestId,
        string engineVersion = "1.1.0",
        string analysisVersion = "p1-methods-test",
        string inputFingerprint = "0123456789abcdef",
        string generatedAt = "2026-11-24T12:04:03+00:00",
        AiContractUsageContext usageContext = AiContractUsageContext.NonCommercialEvaluation)
        => new()
        {
            JobId = jobId,
            ContractVersion = contractVersion,
            Result = new AiContractAnalysisResult
            {
                ContractVersion = resultContractVersion,
                EngineVersion = engineVersion,
                AnalysisVersion = analysisVersion,
                RequestId = requestId,
                InputFingerprint = inputFingerprint,
                GeneratedAt = generatedAt,
                UsageContext = usageContext,
                Status = status,
                Designs = designs ?? [Design(StatusFor(status))],
                Datasets = datasets ?? [],
                ProviderRequests = providerRequests ?? [],
                Comparison = comparison,
                Warnings = warnings ?? [],
                Limitations = limitations ?? [],
            },
            Files = files ?? [],
            Timings = timings ?? new AiContractTimings { TotalS = 1.0, Modules = [] },
        };

    public static AiContractOutputFile File(
        string path = "00_baseline/context_osm.geojson",
        string mediaType = "application/geo+json",
        long bytes = 1,
        string sha256 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")
        => new() { Path = path, MediaType = mediaType, Bytes = bytes, Sha256 = sha256 };

    public static JsonElement Design(
        string status = "succeeded",
        string? id = "baseline",
        string? kind = "baseline",
        string? name = "Baseline",
        string analysisMode = "design",
        string metrics = "[]",
        string findings = "[]",
        string recommendations = "[]",
        string layers = "[]",
        string objectives = "[]",
        string warnings = "[]",
        string hotspots = "[]",
        string siteContext = "[]",
        string package = "null")
        => Json($$"""
        {
          "design_id": {{Q(id)}},
          "design_name": {{Q(name)}},
          "kind": {{Q(kind)}},
          "status": {{Q(status)}},
          "analysis_mode": {{Q(analysisMode)}},
          "modules": {},
          "metrics": {{metrics}},
          "findings": {{findings}},
          "recommendations": {{recommendations}},
          "layers": {{layers}},
          "objectives": {{objectives}},
          "warnings": {{warnings}},
          "hotspots": {{hotspots}},
          "site_context": {{siteContext}},
          "package": {{package}}
        }
        """);

    public static JsonElement Dataset(string id = "dst_1", string sourceId = "open_meteo_archive")
        => Json($$"""
        {
          "id": {{Q(id)}},
          "source_id": {{Q(sourceId)}},
          "dataset_type": "weather_daily",
          "data_nature": "observed",
          "approval_status": "approved",
          "approval_label": "Approved",
          "terms_confirmed": true,
          "license": "CC-BY-4.0",
          "attribution": "Example"
        }
        """);

    public static JsonElement ProviderRequest(string outcome = "cache_hit")
        => Json($$"""
        {
          "provider": "open_meteo_archive",
          "url": "https://example.test/archive",
          "status_code": null,
          "duration_ms": 0,
          "outcome": {{Q(outcome)}},
          "attempt": 0,
          "cache_hit": 1,
          "message": "",
          "at": "2026-11-24T12:04:03+00:00"
        }
        """);

    public static JsonElement Comparison()
        => Json("""{"baseline_id":"baseline","alternative_ids":["alternative"],"rows":[],"statement":"preserved"}""");

    private static string StatusFor(AiContractAnalysisStatus status) => status switch
    {
        AiContractAnalysisStatus.Succeeded => "succeeded",
        AiContractAnalysisStatus.PartiallySucceeded => "partially_succeeded",
        AiContractAnalysisStatus.Failed => "failed",
        _ => "succeeded",
    };

    private static string Q(string? value) => value is null ? "null" : JsonSerializer.Serialize(value);
}
