using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;

namespace Urbanova.UnitTests;

/// <summary>
/// Integrity tests for the closed final S20 AI baseline fixture set
/// (<c>Fixtures/AiEngine/df668dd</c>). Hashes are recomputed from the bytes copied into the
/// test output directory and compared both to the manifest and to independent constants taken
/// from the verified AI clone at the pinned SHA, so a hand edit, a re-copy or a line-ending
/// conversion fails CI without the AI checkout being present.
/// </summary>
public sealed class AiS20FinalBaselineFixtureIntegrityTests
{
    private const string FinalAiSha = "df668ddfa1939705890c342ddf5a281d05b495d7";
    private const string ImageSourceSha = "bf474200f9f8937629e0c0698f4c877fb82b258a";
    private const string ImageTag = "ghcr.io/urbanoova/urbanova-engine:sha-bf47420";
    private const string AiRepoUrl = "https://github.com/Urbanoova/urbanova-1.1";
    private const string HistoricalAiSha = "8d428521c5ef418e8e7f5d7bf8880efc2b057dd3";

    private const string FixtureDirectoryName = "Fixtures/AiEngine/df668dd";
    private const string HistoricalE1DirectoryName = "Fixtures/AiEngine/8d42852";
    private const string HistoricalE2DirectoryName = "Fixtures/AiEngine/8d42852/Contract";

    private static readonly string[] ExpectedFiles =
    [
        "schemas/analysis_request.schema.json",
        "schemas/analysis_result.schema.json",
        "schemas/service_openapi.json",
        "examples/service/analyse.request.sample_site.json",
        "examples/service/analyse.response.sample_site.json",
        "examples/service/analyse.request.nc01.json",
        "examples/service/analyse.response.nc01.json",
        "examples/service/analyse.request.invalid.json",
        "examples/service/health.json",
        "examples/service/ready.json",
        "examples/service/error.401.json",
        "examples/service/error.503.json",
        "examples/service/extract_plan.response.json",
        "examples/service/extract_rules.response.json",
        "examples/service/ai_insights.response.json",
        "examples/service/report.request.en.json",
        "examples/service/report.request.ar.json",
        "examples/service/report.response.en.json",
        "examples/service/report.response.ar.json",
    ];

    private static string Directory { get; } = Path.Combine(AppContext.BaseDirectory, FixtureDirectoryName);

    private static string HistoricalE1Directory { get; } = Path.Combine(AppContext.BaseDirectory, HistoricalE1DirectoryName);

    private static string HistoricalE2Directory { get; } = Path.Combine(AppContext.BaseDirectory, HistoricalE2DirectoryName);

    private static JsonObject Manifest() => JsonNode.Parse(File.ReadAllText(Path.Combine(Directory, "manifest.json")))!.AsObject();

    private static string ManifestProperty(JsonObject manifest, string name) =>
        manifest[name]!.GetValue<string>()!;

    private static JsonObject[] ManifestFiles(JsonObject manifest) =>
        manifest["files"]!.AsArray().Select(node => node!.AsObject()).ToArray();

    private static string FileHash(string relativePath) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(Directory, relativePath))));

    private static byte[] FixtureBytes(string relativePath) =>
        File.ReadAllBytes(Path.Combine(Directory, relativePath));

    [Fact]
    public void Manifest_ParsesAndPinsTheFinalBaselineIdentity()
    {
        using var parsed = JsonDocument.Parse(File.ReadAllText(Path.Combine(Directory, "manifest.json")));
        parsed.RootElement.ValueKind.Should().Be(JsonValueKind.Object);

        var manifest = Manifest();

        ManifestProperty(manifest, "schema").Should().Be("urbanova.ai-final-baseline-fixtures/v1");
        ManifestProperty(manifest, "fixtureFamily").Should().Be("final-s20-baseline");
        ManifestProperty(manifest, "repository").Should().Be("Urbanoova/urbanova-1.1");
        ManifestProperty(manifest, "branch").Should().Be("main");
        ManifestProperty(manifest, "aiSha").Should().Be(FinalAiSha,
            "the full 40-hex final S20 SHA is pinned; short SHAs or other trees are not accepted");
        ManifestProperty(manifest, "aiSha").Should().HaveLength(40);
        ManifestProperty(manifest, "aiSha").Should().MatchRegex("^[0-9a-f]{40}$");
        ManifestProperty(manifest, "imageSourceSha").Should().Be(ImageSourceSha);
        ManifestProperty(manifest, "imageSourceSha").Should().HaveLength(40);
        ManifestProperty(manifest, "imageSourceSha").Should().MatchRegex("^[0-9a-f]{40}$");
        ManifestProperty(manifest, "imageTag").Should().Be(ImageTag,
            "only the immutable sha-bf47420 tag is evidence; moving tags are not accepted");
        ManifestProperty(manifest, "handoverContractVersion").Should().Be("2.0");
        ManifestProperty(manifest, "hashAlgorithm").Should().Be("SHA-256");
        ManifestProperty(manifest, "hashByteRule").Should()
            .Contain("LF").And.Contain("0x0D").And.Contain("-text");
        ManifestProperty(manifest, "fixtureDirectory").Should()
            .Be("backend/tests/Urbanova.UnitTests/Fixtures/AiEngine/df668dd");
    }

    [Fact]
    public void Manifest_ListsExactlyTheClosedInventory()
    {
        var files = ManifestFiles(Manifest()).Select(entry => ManifestProperty(entry, "file")).ToArray();

        files.Should().BeEquivalentTo(ExpectedFiles,
            "the final S20 inventory is closed and enforced here; new files must be added through the manifest");
        files.Should().OnlyHaveUniqueItems("duplicate manifest entries would hide a second copy of a fixture");
        ManifestFiles(Manifest()).Should().HaveCount(ExpectedFiles.Length);
    }

    [Fact]
    public void Directory_ContainsOnlyTheManifestTheReadmeAndTheInventory()
    {
        var actualFiles = System.IO.Directory.GetFiles(Directory, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(Directory, path).Replace('\\', '/'))
            .ToHashSet(StringComparer.Ordinal);

        actualFiles.Should().BeEquivalentTo(ExpectedFiles.Append("manifest.json").Append("README.md"),
            "no extra or missing fixture file is allowed; only manifest.json and README.md are non-fixture files");
    }

    [Theory]
    [InlineData("schemas/analysis_request.schema.json", "BB39E6E51E0B5403DBF05D30869A76CDB5845D5BAF3586BBB5089887938B5BE3", 19624)]
    [InlineData("schemas/analysis_result.schema.json", "4578C16D082CF22BA3D02A0BF7D56FA90FD588DFA7C6F6667D4A0FDEF5F4DBBF", 36658)]
    [InlineData("schemas/service_openapi.json", "95A474F58C946F020FF4452CBAF7D03F4D5B706AFB7F1E4642F1BBB3F2D90DEF", 132700)]
    [InlineData("examples/service/analyse.request.sample_site.json", "464AFEF8F3F80C29C54188AAAB440350CCD2F8C3F8E1EFAAB063016A6FF0FBD1", 30825)]
    [InlineData("examples/service/analyse.response.sample_site.json", "3951E1E9ECB8B499768D77C532C19D0AD6DF12B4F08EEFF60F3064100121C713", 875951)]
    [InlineData("examples/service/analyse.request.nc01.json", "61C5A4EABE9FCEDF5EE52858D4C6DD02D3DA2C0B062052EC2655414804D02235", 163539)]
    [InlineData("examples/service/analyse.response.nc01.json", "F03DB5502B9338E0D0584E5371BA0D35CC0612ADD6F1713D0A677AF2DC1CDCF9", 3129918)]
    [InlineData("examples/service/analyse.request.invalid.json", "9429DA5D440B50DF04456007D25A94DEEDB1477BA86525C39BE4A52371A017A1", 29905)]
    [InlineData("examples/service/health.json", "9376ED3D27C39E7247510670B9C6ACE6EC6503017CBF95BC0FD32E9F1CFEC7D1", 97)]
    [InlineData("examples/service/ready.json", "F904D343F36F160D259BF0C595AB126549367FD81D668805FC348FF8D05BC7FC", 819)]
    [InlineData("examples/service/error.401.json", "0F2F722A7636DB48B4DEA8937825B56C9FADF794CA17F919ECBB4625617BE84C", 181)]
    [InlineData("examples/service/error.503.json", "6484D93A74788DE1A2809B2BA45DFA9434915E3D6322FCE9085990FA8784D908", 227)]
    [InlineData("examples/service/extract_plan.response.json", "CA27AB7F06FD0F58CC2D26F6C68BAE9D33DB08307041379BBFDB44B1C281E805", 149243)]
    [InlineData("examples/service/extract_rules.response.json", "C32644FB0F7FF3309FD9079087CD8AFFE3DFC804D47A8CEBD6E989A55A2BDD27", 4313)]
    [InlineData("examples/service/ai_insights.response.json", "DC706AF63B283D93CD1620F4AC3BF5EFBFB47E18F294FF8B7E2EFBA18117FDCC", 11116)]
    [InlineData("examples/service/report.request.en.json", "2F846A2D825809B5E60096598863642ACE4F0B82D2C87804316108BEDED8252C", 884107)]
    [InlineData("examples/service/report.request.ar.json", "2574FD8A41121C4E46DCE3716F7799DDD6FEF61BF5AFCD8910D3C444B6B60FCC", 884107)]
    [InlineData("examples/service/report.response.en.json", "C5A30D4CE85962FA1D63829BC875633CB4C83218242488654BA3B767B185BF4C", 2074)]
    [InlineData("examples/service/report.response.ar.json", "A78E115FB1802C0C4B8604C1342C5E55388E8CF36082225CDFD1012CF118A08A", 763)]
    public void EveryFixture_MatchesTheManifestHashAndLength(string relativePath, string expectedSha256, int expectedByteLength)
    {
        var bytes = FixtureBytes(relativePath);
        var destinationHash = Convert.ToHexString(SHA256.HashData(bytes));

        destinationHash.Should().Be(expectedSha256,
            "the fixture must be byte-identical to the AI committed blob at {0}", FinalAiSha);
        bytes.Length.Should().Be(expectedByteLength);

        var entry = ManifestFiles(Manifest()).Single(e => ManifestProperty(e, "file") == relativePath);

        ManifestProperty(entry, "sha256").Should().Be(destinationHash);
        entry["byteLength"]!.GetValue<int>().Should().Be(expectedByteLength,
            "the manifest records the same length as the destination file");
        ManifestProperty(entry, "kind").Should().NotBeNullOrWhiteSpace();
        ManifestProperty(entry, "purpose").Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void EveryFixture_ParsesAsJson()
    {
        foreach (var relativePath in ExpectedFiles)
        {
            using var document = JsonDocument.Parse(FixtureBytes(relativePath));
            document.RootElement.ValueKind.Should().NotBe(JsonValueKind.Undefined, "{0} must be a JSON document", relativePath);
        }
    }

    [Fact]
    public void EveryFixture_IsLfOnlyAndNeverReliesOnCrlfConversion()
    {
        foreach (var relativePath in ExpectedFiles.Append("manifest.json"))
        {
            var bytes = FixtureBytes(relativePath);

            bytes.Should().NotContain((byte)0x0D,
                "{0} is pinned as LF-only bytes; a carriage return would make the hash platform dependent", relativePath);
            bytes.Should().Contain((byte)0x0A,
                "{0} must be LF-delimited JSON text", relativePath);
        }
    }

    [Fact]
    public void Manifest_RecordsTheIndependentlyObservedVerificationCounts()
    {
        var verification = Manifest()["verification"]!.AsObject();

        ManifestProperty(verification, "python").Should().Be("3.11.9");
        verification["focusedPassed"]!.GetValue<int>().Should().Be(173);
        verification["focusedSkipped"]!.GetValue<int>().Should().Be(2);
        verification["fullCollected"]!.GetValue<int>().Should().Be(624,
            "624 tests were collected; the handover's earlier ~623 figure was not forced");
        verification["fullPassed"]!.GetValue<int>().Should().Be(620);
        verification["fullSkipped"]!.GetValue<int>().Should().Be(4);
        verification["fullFailed"]!.GetValue<int>().Should().Be(0);
        verification["fullCollected"]!.GetValue<int>().Should().Be(
            verification["fullPassed"]!.GetValue<int>()
            + verification["fullSkipped"]!.GetValue<int>()
            + verification["fullFailed"]!.GetValue<int>());
    }

    [Fact]
    public void Manifest_ContainsNoMachineSpecificPathsOrCredentials()
    {
        var raw = File.ReadAllText(Path.Combine(Directory, "manifest.json"));

        raw.Should().NotContain("C:\\").And.NotContain("Users\\").And.NotContain("\\\\");
        raw.Should().NotContain("ghp_").And.NotContain("github_pat_").And.NotContain("Bearer ");

        foreach (var entry in ManifestFiles(Manifest()))
        {
            var file = ManifestProperty(entry, "file");

            file.Should().NotStartWith("/").And.NotStartWith("\\");
            file.Should().NotContain("..");
            file.Should().NotContain("\\", "manifest paths are repository-relative with forward slashes");
            file.Should().MatchRegex("^(schemas|examples/service)/[A-Za-z0-9_.-]+\\.json$");
        }
    }

    [Fact]
    public void Manifest_MarksOnlyTheNegativeAnalyseRequestAsInvalid()
    {
        var entries = ManifestFiles(Manifest());

        foreach (var entry in entries)
        {
            var file = ManifestProperty(entry, "file");
            var kind = ManifestProperty(entry, "kind");
            var expectedInvalid = file == "examples/service/analyse.request.invalid.json";

            kind.Contains("invalid", StringComparison.OrdinalIgnoreCase).Should().Be(expectedInvalid,
                "{0} is {1} fixture", file, expectedInvalid ? "the negative" : "a positive");
        }
    }

    [Fact]
    public void Historical_8d42852Baseline_StillExistsAndRemainsIndependentlyTestable()
    {
        System.IO.Directory.Exists(HistoricalE1Directory).Should().BeTrue(
            "the historical E1 fixture family must not be replaced or removed");
        System.IO.Directory.Exists(HistoricalE2Directory).Should().BeTrue(
            "the historical E2 contract fixture family must not be replaced or removed");

        var e1Manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(HistoricalE1Directory, "manifest.json")))!.AsObject();
        var e2Manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(HistoricalE2Directory, "manifest.json")))!.AsObject();

        ManifestProperty(e1Manifest, "aiSha").Should().Be(HistoricalAiSha);
        ManifestProperty(e2Manifest, "aiSha").Should().Be(HistoricalAiSha);

        foreach (var (manifest, directory) in new[] { (e1Manifest, HistoricalE1Directory), (e2Manifest, HistoricalE2Directory) })
        {
            var entries = manifest["files"]!.AsArray().Select(node => node!.AsObject()).ToArray();

            entries.Should().NotBeEmpty();
            foreach (var entry in entries)
            {
                var historicalFile = Path.Combine(directory, ManifestProperty(entry, "file").Replace('/', Path.DirectorySeparatorChar));
                File.Exists(historicalFile).Should().BeTrue("{0} is part of the historical baseline", historicalFile);
                new FileInfo(historicalFile).Length.Should().BePositive();
            }
        }

        typeof(AiContractFixtureIntegrityTests).Should().NotBeNull(
            "the historical E2 integrity suite remains present alongside the new final-baseline suite");
        typeof(AiEngineFixtures).Should().NotBeNull(
            "the historical E1 fixture helper remains present alongside the new final-baseline suite");
    }

    [Fact]
    public void FinalAndHistoricalBaselines_AreSeparateAndDistinct()
    {
        ManifestProperty(Manifest(), "aiSha").Should().NotBe(HistoricalAiSha);

        var final = Path.GetFullPath(Directory);
        var historicalE1 = Path.GetFullPath(HistoricalE1Directory);
        var historicalE2 = Path.GetFullPath(HistoricalE2Directory);

        final.Should().NotBe(historicalE1).And.NotBe(historicalE2);
        historicalE2.Should().StartWith(historicalE1 + Path.DirectorySeparatorChar,
            "the historical E2 contract family stays nested under the historical E1 directory");
        final.Should().NotStartWith(historicalE1 + Path.DirectorySeparatorChar,
            "the final baseline is not a child of the historical baseline");
        historicalE1.Should().NotStartWith(final + Path.DirectorySeparatorChar,
            "the historical baseline is not a child of the final baseline");
    }
}
