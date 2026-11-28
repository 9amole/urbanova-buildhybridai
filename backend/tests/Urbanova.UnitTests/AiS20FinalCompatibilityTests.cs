using System.Text;
using System.Text.Json.Nodes;
using FluentAssertions;

namespace Urbanova.UnitTests;

/// <summary>
/// Focused E2 compatibility evidence for the final S20 AI baseline (<c>Fixtures/AiEngine/df668dd</c>)
/// against the historical Contract 2.0 evidence (<c>Fixtures/AiEngine/8d42852/Contract</c>). The
/// historical checkout stores its fixtures with CRLF; the final fixture family is pinned as LF-only
/// bytes. Content comparisons below normalize the historical checkout to the pinned LF form and never
/// modify either fixture set.
/// </summary>
public sealed class AiS20FinalCompatibilityTests
{
    private const string FinalDirectoryName = "Fixtures/AiEngine/df668dd";
    private const string HistoricalE2DirectoryName = "Fixtures/AiEngine/8d42852/Contract";

    private static string FinalDirectory { get; } = Path.Combine(AppContext.BaseDirectory, FinalDirectoryName);

    private static string HistoricalE2Directory { get; } = Path.Combine(AppContext.BaseDirectory, HistoricalE2DirectoryName);

    private static byte[] FinalBytes(string relativePath) =>
        File.ReadAllBytes(Path.Combine(FinalDirectory, relativePath));

    private static byte[] HistoricalBytes(string relativePath) =>
        File.ReadAllBytes(Path.Combine(HistoricalE2Directory, relativePath));

    private static byte[] NormalizeLf(byte[] bytes) =>
        Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n", StringComparison.Ordinal));

    private static JsonNode FinalJson(string relativePath) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(FinalDirectory, relativePath)))!;

    private static JsonNode HistoricalJson(string relativePath) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(HistoricalE2Directory, relativePath)))!;

    [Theory]
    [InlineData("schemas/analysis_request.schema.json")]
    [InlineData("examples/service/analyse.request.sample_site.json")]
    [InlineData("examples/service/analyse.response.sample_site.json")]
    [InlineData("examples/service/analyse.request.nc01.json")]
    [InlineData("examples/service/analyse.response.nc01.json")]
    [InlineData("examples/service/analyse.request.invalid.json")]
    public void FinalAndHistorical_AnalyseContractFiles_AreContentIdenticalAfterLineEndingNormalization(string relativePath)
    {
        var final = FinalBytes(relativePath);
        var historical = HistoricalBytes(relativePath);

        final.Should().NotContain((byte)0x0D, "the final df668dd fixture is pinned as LF-only bytes");
        final.Should().Equal(
            NormalizeLf(historical),
            "the final fixture carries the same committed JSON content as the historical E2 fixture; only the historical checkout's CRLF form differs");
    }

    [Fact]
    public void FinalResultSchema_DiffersFromHistoricalOnlyByTheSearchReportModeDescription()
    {
        var historical = HistoricalJson("schemas/analysis_result.schema.json");
        var final = FinalJson("schemas/analysis_result.schema.json");

        var historicalMode = historical["$defs"]!["SearchReport"]!["properties"]!["mode"]!.AsObject();
        var finalMode = final["$defs"]!["SearchReport"]!["properties"]!["mode"]!.AsObject();

        var historicalDescription = historicalMode["description"]!.GetValue<string>();
        var finalDescription = finalMode["description"]!.GetValue<string>();

        finalDescription.Should().NotBe(historicalDescription);
        finalDescription.Should().Contain("time budget",
            "the only final result-schema change is the SearchReport.mode wording for the analysis time budget");

        historicalMode.Remove("description");
        finalMode.Remove("description");

        JsonNode.DeepEquals(final, historical).Should().BeTrue(
            "the analysis_result schema change is documentation-only: no field, type, enum or required list changed");
    }

    [Fact]
    public void FinalOpenApi_DocumentsAllTenLiveRoutesAndRequiresReportRequest()
    {
        var openApi = FinalJson("schemas/service_openapi.json");

        openApi["paths"]!.AsObject().Select(path => path.Key).Should().BeEquivalentTo(
        [
            "/internal/health",
            "/internal/ready",
            "/internal/v2/analyse",
            "/internal/v2/extract-plan",
            "/internal/v2/extract-rules",
            "/internal/v2/ai/insights",
            "/internal/v2/ai/ask",
            "/internal/v2/ai/chat",
            "/internal/v2/ai/what-if",
            "/internal/v2/report",
        ], "the final OpenAPI snapshot documents the ten live engine routes");

        var reportRequest = openApi["components"]!["schemas"]!["ReportRequest"]!;

        reportRequest["required"]!.AsArray().Select(value => value!.GetValue<string>())
            .Should().Contain("request", "ReportRequest.request is required upstream at df668dd");
        reportRequest["properties"]!["request"]!["$ref"]!.GetValue<string>()
            .Should().Be("#/components/schemas/AnalysisRequest");
        reportRequest["properties"]!.AsObject().Select(property => property.Key)
            .Should().Contain("insights", "the final report request accepts an optional stored insights answer");
    }

    [Fact]
    public void FinalContractVersion_RemainsTwoPointZero()
    {
        var requestSchema = FinalJson("schemas/analysis_request.schema.json");
        var resultSchema = FinalJson("schemas/analysis_result.schema.json");

        requestSchema["properties"]!["contract_version"]!["enum"]!.AsArray()
            .Select(value => value!.GetValue<string>())
            .Should().Contain("2.0", "the final request schema still accepts Contract 2.0");

        resultSchema["required"]!.AsArray()
            .Select(value => value!.GetValue<string>())
            .Should().Contain("contract_version", "the final result schema still requires contract_version");
    }
}
