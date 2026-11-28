using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;

namespace Urbanova.UnitTests;

/// <summary>
/// E2 baseline-integrity tests for the AI Contract 2.0 fixtures copied byte-for-byte from the
/// pinned AI evidence repository. Every hash asserted here is recomputed from the destination
/// file in <c>Fixtures/AiEngine/8d42852/Contract</c> and compared to the manifest, so a
/// hand-edited or re-copied fixture fails CI even without the AI checkout being present.
/// </summary>
public sealed class AiContractFixtureIntegrityTests
{
    private const string AiRepoUrl = "https://github.com/Urbanoova/urbanova-1.1";
    private const string FullAiSha = "8d428521c5ef418e8e7f5d7bf8880efc2b057dd3";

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
    ];

    private static JsonObject Manifest() => AiContractFixtures.LoadObject("manifest.json");

    private static string ManifestProperty(JsonObject manifest, string name) =>
        manifest[name]!.GetValue<string>()!;

    private static JsonArray ManifestFiles(JsonObject manifest) =>
        (JsonArray)manifest["files"]!;

    [Fact]
    public void Manifest_PinsTheFullAiSha()
    {
        var manifest = Manifest();

        ManifestProperty(manifest, "aiSha").Should().Be(FullAiSha,
            "the full 40-hex SHA is pinned; short SHAs or other trees are not accepted");
        ManifestProperty(manifest, "aiSha").Length.Should().Be(40);
        ManifestProperty(manifest, "aiRepoUrl").Should().Be(AiRepoUrl);
        ManifestProperty(manifest, "schema").Should().Be("urbanova.ai-contract-fixtures/v1");
        ManifestProperty(manifest, "fixtureFamily").Should().Be("contract");
        ManifestProperty(manifest, "fixtureDirectory").Should().Be("backend/tests/Urbanova.UnitTests/Fixtures/AiEngine/8d42852/Contract");
    }

    [Fact]
    public void Manifest_IsPresentAndWellFormed()
    {
        using var _ = AiContractFixtures.LoadManifest();
        AiContractFixtures.ReadRaw("manifest.json").Should().Contain("\"aiSha\"");
    }

    [Fact]
    public void Manifest_ListsExactlyTheApprovedFiles()
    {
        var files = ManifestFiles(Manifest()).Cast<JsonObject>().Select(f => ManifestProperty(f, "file")).ToArray();

        files.Should().BeEquivalentTo(ExpectedFiles,
            "only the approved initial compatibility set is pinned: the three schemas plus the five approved analyse fixtures");
    }

    [Theory]
    [InlineData("schemas/analysis_request.schema.json")]
    [InlineData("schemas/analysis_result.schema.json")]
    [InlineData("schemas/service_openapi.json")]
    [InlineData("examples/service/analyse.request.sample_site.json")]
    [InlineData("examples/service/analyse.response.sample_site.json")]
    [InlineData("examples/service/analyse.request.nc01.json")]
    [InlineData("examples/service/analyse.response.nc01.json")]
    [InlineData("examples/service/analyse.request.invalid.json")]
    public void EveryCopiedFile_HasAMatchingManifestEntry(string fileName)
    {
        var manifest = Manifest();

        var entry = ManifestFiles(manifest).Cast<JsonObject>()
            .FirstOrDefault(f => ManifestProperty(f, "file") == fileName);

            entry.Should().NotBeNull($"{fileName} must be pinned in manifest.json");
            ManifestProperty(entry!, "sourceRepoUrl").Should().Be(AiRepoUrl);
            var sourcePath = ManifestProperty(entry!, "sourcePath");
            sourcePath.Should().Be(fileName);
            (sourcePath.StartsWith("schemas/") || sourcePath.StartsWith("examples/service/")).Should().BeTrue();
            ManifestProperty(entry!, "aiSha").Should().Be(FullAiSha);
    }

    [Theory]
    [InlineData("schemas/analysis_request.schema.json", "B172B295A231592DAAA1682AF9D54ACC523229BEC06241285A65C1DD23AA3E49", 20394)]
    [InlineData("schemas/analysis_result.schema.json", "A3CF21C4CA1C73A55B764D3266F31DA8D25864123CBF5F82B4B7400B8E580828", 38067)]
    [InlineData("schemas/service_openapi.json", "26759D3E67A42C22BE4E6F820C11383DB700309C6FB2C7AC4030B752ACA23A01", 136368)]
    [InlineData("examples/service/analyse.request.sample_site.json", "892618AD3138DEA6D55734660BBC4B07DABA305B97C6C69F59A5CD01EDCF54ED", 31967)]
    [InlineData("examples/service/analyse.response.sample_site.json", "DFC520B758F9F998769A33C235BCED4A020ABCE425A9513B5BCD6F067814493C", 875952)]
    [InlineData("examples/service/analyse.request.nc01.json", "76B19B949B7F9A5699A54F03C8FB864C1C0090E28215C7DB8D644F5474A5084F", 169482)]
    [InlineData("examples/service/analyse.response.nc01.json", "873BA86DE0E584FC48CC2DF11FD414FE2451B4ED3452DAC0FC9D3F30A4180863", 3129919)]
    [InlineData("examples/service/analyse.request.invalid.json", "FD588D76E6E9CC71F8BA37C77466082A33EC795D5F1FE66D4EF2A44A200F3C7B", 31009)]
    public void EveryCopiedFile_MatchesTheManifestHashAndLength(string fileName, string expectedSha256, int expectedByteLength)
    {
        using var _ = AiContractFixtures.LoadDocument(fileName);
        var destinationHash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(AiContractFixtures.ReadBytes(fileName)));

        destinationHash.Should().Be(expectedSha256,
            "the destination must be byte-identical to the AI source at SHA 8d42852");
        AiContractFixtures.ReadBytes(fileName).Length.Should().Be(expectedByteLength);

        var entry = ManifestFiles(Manifest()).Cast<JsonObject>()
            .First(f => ManifestProperty(f, "file") == fileName);

        ManifestProperty(entry, "sha256").Should().Be(destinationHash);
        entry["byteLength"]!.GetValue<int>().Should().Be(expectedByteLength,
            "the manifest records the same length as the destination file");
        ManifestProperty(entry, "verificationDate").Should().NotBeNullOrWhiteSpace();
        ManifestProperty(entry, "purpose").Should().NotBeNullOrWhiteSpace();
        ManifestProperty(entry, "kind").Should().NotBeNullOrWhiteSpace();
    }

    [Theory]
    [InlineData("schemas/analysis_request.schema.json", true)]
    [InlineData("schemas/analysis_result.schema.json", true)]
    [InlineData("examples/service/analyse.request.sample_site.json", true)]
    [InlineData("examples/service/analyse.response.sample_site.json", true)]
    [InlineData("examples/service/analyse.request.nc01.json", true)]
    [InlineData("examples/service/analyse.response.nc01.json", true)]
    [InlineData("examples/service/analyse.request.invalid.json", false)]
    public void Fixtures_HaveExpectedValidOrInvalidKind(string fileName, bool expectedValid)
    {
        var entry = ManifestFiles(Manifest()).Cast<JsonObject>()
            .First(f => ManifestProperty(f, "file") == fileName);

        var kind = ManifestProperty(entry, "kind");
        var isInvalid = kind.Contains("invalid", StringComparison.OrdinalIgnoreCase);

        if (expectedValid)
        {
            isInvalid.Should().BeFalse($"{fileName} is a positive fixture");
        }
        else
        {
            isInvalid.Should().BeTrue($"the invalid request fixture must be marked invalid in the manifest");
        }
    }

    [Fact]
    public void FixturePaths_NeverResolveOutsideThePinnedDirectory()
    {
        var pinnedDirectory = Path.GetFullPath(AiContractFixtures.Directory);

        foreach (var fileName in ExpectedFiles)
        {
            var entry = ManifestFiles(Manifest()).Cast<JsonObject>()
                .First(f => ManifestProperty(f, "file") == fileName);
            var relativePath = Path.GetFullPath(Path.Combine(AiContractFixtures.Directory, fileName));

            relativePath.Should().StartWith(pinnedDirectory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                "{0} must stay inside the pinned fixture directory", fileName);
            relativePath.Should().NotContain("..");
            entry["file"]!.GetValue<string>().Should().NotContain("..");
            entry["file"]!.GetValue<string>().Should().NotStartWith("/").And.NotStartWith("\\");
        }
    }

    [Fact]
    public void Directory_ContainsOnlyTheManifestAndTheApprovedFiles()
    {
        var actualFiles = Directory.GetFiles(AiContractFixtures.Directory, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(AiContractFixtures.Directory, path).Replace('\\', '/'))
            .ToHashSet(StringComparer.Ordinal);

        actualFiles.Should().BeEquivalentTo(ExpectedFiles.Append("manifest.json").Append("README.md"),
            "the contract fixture directory is a closed set: new files must be added through the manifest");
    }

    [Fact]
    public void E2_And_E1_FixtureFamilies_AreSeparate()
    {
        var e1Manifest = AiEngineFixtures.ReadRaw("manifest.json");

        e1Manifest.Should().NotContain("analysis_request.schema.json");
        AiContractFixtures.ReadRaw("manifest.json").Should().NotContain("health.json");

        var e1ContractNames = Directory.GetFiles(AiEngineFixtures.Directory, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetFileName(path))
            .ToHashSet();

        e1ContractNames.Should().NotContain(ExpectedFiles,
            "contract files are not duplicated under the E1 family directory");
    }
}
