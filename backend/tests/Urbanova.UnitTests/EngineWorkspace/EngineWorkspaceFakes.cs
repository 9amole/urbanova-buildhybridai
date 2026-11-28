using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Urbanova.Application.AiEngine;
using Urbanova.Application.AiEngine.Contract2;
using Urbanova.Application.EngineWorkspaces;
using Urbanova.Infrastructure.AiEngine;
using Urbanova.Infrastructure.Analysis;
using Urbanova.UnitTests.AiEngine.E3;
using EngineWorkspaceRow = Urbanova.Domain.Entities.EngineWorkspace;

namespace Urbanova.UnitTests.EngineWorkspace;

/// <summary>Named test values (the NC-01 case study site and the engine's documented defaults).</summary>
internal static class TestValues
{
    public const string Tenant = "local-dev";
    public const double SiteLatitude = 29.99681;
    public const double SiteLongitude = 31.4825;
    public const string ProjectName = "MOCK NC-01";
    public const string LocationLabel = "New Cairo, Egypt";
    public const string RulesDocument = "nc01_planning_conditions.pdf";
    public const string UtmZone36N = "32636";
    public const double MaxHeightM = 16.0;
    public const double CoveragePct = 35.0;
    public const string SiteBoundaryGeoJson =
        """{"type":"Polygon","coordinates":[[[31.4808,29.9954],[31.4841,29.9954],[31.4841,29.9981],[31.4808,29.9954]]]}""";
}

internal sealed class FakeStore : IEngineWorkspaceStore
{
    public readonly Dictionary<Guid, EngineProjectInfo> Projects = [];
    public readonly Dictionary<Guid, EngineWorkspaceRow> Rows = [];

    public Task<EngineProjectInfo?> GetProjectAsync(Guid projectId, CancellationToken ct) =>
        Task.FromResult(Projects.GetValueOrDefault(projectId));

    public Task<EngineWorkspaceRow?> LoadAsync(Guid projectId, CancellationToken ct) =>
        Task.FromResult(Rows.GetValueOrDefault(projectId));

    public Task<EngineWorkspaceRow> UpdateAsync(Guid projectId, Action<EngineWorkspaceRow> mutate, CancellationToken ct)
    {
        if (!Rows.TryGetValue(projectId, out var row))
        {
            Rows[projectId] = row = new EngineWorkspaceRow { ProjectId = projectId };
        }

        mutate(row);
        return Task.FromResult(row);
    }
}

/// <summary>Quick-route engine fake: each call runs the next scripted answer (a JSON body or an exception).</summary>
internal sealed class FakeEngine : IEngineServiceClient
{
    public readonly Queue<Func<JsonElement>> Answers = new();
    public readonly List<(string Route, string? Body)> Calls = [];

    public Func<byte[], JsonElement>? OnReport { get; set; }

    private JsonElement Next(string route, string? body)
    {
        Calls.Add((route, body));
        return Answers.Dequeue()();
    }

    public Task<JsonElement> ExtractPlanAsync(string fileName, string? contentType, byte[] content, string siteJson, string? epsg, string tenantId, string requestId, CancellationToken ct) =>
        Task.FromResult(Next("extract-plan", siteJson));

    public Task<JsonElement> ExtractRulesAsync(string fileName, string? contentType, byte[] content, string tenantId, string requestId, CancellationToken ct) =>
        Task.FromResult(Next("extract-rules", null));

    public Task<JsonElement> ReportAsync(byte[] jsonBody, string requestId, CancellationToken ct)
    {
        Calls.Add(("report", Encoding.UTF8.GetString(jsonBody)));
        return Task.FromResult(OnReport!(jsonBody));
    }
}

/// <summary>Analyse fake: answers with the pinned NC-01 response, re-correlated to the submitted job and request id.</summary>
internal sealed class FakeAnalyseClient : IAiEngineAnalyseClient
{
    public readonly List<AiAnalyseEnvelope> Requests = [];
    public readonly Queue<Exception> Failures = new();

    public Task<AiContractAnalyseResponse> AnalyseAsync(AiAnalyseEnvelope request, string requestId, CancellationToken cancellationToken = default)
    {
        Requests.Add(request);
        if (Failures.Count > 0)
        {
            throw Failures.Dequeue();
        }

        var response = JsonSerializer.Deserialize<AiContractAnalyseResponse>(
            E3TestSupport.ReadFixture(E3TestSupport.ResponseNc01), AiContract2Json.StrictResponseOptions)!;
        response.JobId = request.JobId;
        response.Result.RequestId = requestId;
        return Task.FromResult(response);
    }
}

internal sealed class FakeProbe(string status = "ok") : IAiEngineServiceProbe
{
    public Task<AiEngineHealthResponse> GetHealthAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task<AiEngineReadinessResponse> GetReadinessAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new AiEngineReadinessResponse { Status = status, Checks = [] });
}

internal sealed class WorkspaceHarness : IDisposable
{
    public static readonly Guid ProjectId = Guid.Parse("11111111-2222-3333-4444-555555555555");

    public FakeStore Store { get; } = new();
    public FakeEngine Engine { get; } = new();
    public FakeAnalyseClient Analyse { get; } = new();
    public List<TimeSpan> Delays { get; } = [];
    public string FileStoreRoot { get; } = Path.Combine(Path.GetTempPath(), "urbanova-ws-tests", Guid.NewGuid().ToString("N"));
    public EngineWorkspaceService Service { get; }

    public WorkspaceHarness(bool withSite = true)
    {
        Directory.CreateDirectory(FileStoreRoot);
        Store.Projects[ProjectId] = new EngineProjectInfo(
            ProjectId, TestValues.ProjectName, withSite ? TestValues.SiteLatitude : null, withSite ? TestValues.SiteLongitude : null,
            TestValues.SiteBoundaryGeoJson, "New Cairo", "Egypt");

        Service = new EngineWorkspaceService(
            Store, Engine, Analyse, new FakeProbe(),
            Options.Create(new EngineWorkspaceOptions { TenantId = TestValues.Tenant, FileStoreRoot = FileStoreRoot }),
            new EngineRunGate(),
            new EngineRetryPolicy((d, _) => { Delays.Add(d); return Task.CompletedTask; }),
            TimeProvider.System,
            NullLogger<EngineWorkspaceService>.Instance);
    }

    public static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    public static JsonElement Fc(int buildings = 1) => Json(
        "{\"type\":\"FeatureCollection\",\"features\":[" + string.Join(",", Enumerable.Range(0, buildings).Select(i =>
            $"{{\"type\":\"Feature\",\"geometry\":{{\"type\":\"Polygon\",\"coordinates\":[[[31.481,29.996],[31.4811,29.996],[31.4811,29.9961],[31.481,29.996]]]}},\"properties\":{{\"feature_type\":\"building\",\"height_m\":{12 + i},\"floors\":4}}}}")) + "]}");

    /// <summary>Writes the PDF where the engine's local FileStore would, and returns the engine's report answer.</summary>
    public JsonElement WriteReport(byte[] request, byte[] pdf, string? claimedSha = null, long? claimedBytes = null)
    {
        using var doc = JsonDocument.Parse(request);
        var prefix = doc.RootElement.GetProperty("output_prefix").GetString()!;
        var name = doc.RootElement.GetProperty("lang").GetString() == "ar" ? "report_ar.pdf" : "report.pdf";
        var dir = Path.Combine(FileStoreRoot, prefix.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, name), pdf);
        var sha = claimedSha ?? Convert.ToHexStringLower(SHA256.HashData(pdf));
        return Json($$"""{"files":[{"path":"report.html","media_type":"text/html","bytes":1,"sha256":"{{new string('0', 64)}}"},{"path":"{{name}}","media_type":"application/pdf","bytes":{{claimedBytes ?? pdf.Length}},"sha256":"{{sha}}"}]}""");
    }

    public void Dispose()
    {
        try { Directory.Delete(FileStoreRoot, recursive: true); } catch (IOException) { }
    }
}

internal static class Upload
{
    public static EngineUpload Of(string name, string content = "0 SECTION") =>
        new(name, "application/octet-stream", new MemoryStream(Encoding.UTF8.GetBytes(content)), Encoding.UTF8.GetByteCount(content));
}
