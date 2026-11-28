using FluentAssertions;
using Urbanova.Application.AiEngine.Contract2;
using Urbanova.Application.AiEngine.Results;

namespace Urbanova.UnitTests.AiEngine.E4;

/// <summary>
/// E4 file-manifest safety. Only returned metadata is validated; no file is opened, joined to a local root, downloaded
/// or transformed into a storage key. Paths are validated with ordinal semantics and preserved verbatim.
/// </summary>
public sealed class AiResultNormalizerFileManifestTests
{
    private static AiResultNormalizationException Failure(params AiContractOutputFile[] files)
    {
        var response = E4TestSupport.Response(files: files.ToList());
        return Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));
    }

    [Fact]
    public void ValidNestedRelativePath_IsAccepted()
    {
        var response = E4TestSupport.Response(files: [E4TestSupport.File("00_baseline/context_osm.geojson")]);

        var normalized = AiResultNormalizer.Normalize(response, E4TestSupport.Context());

        normalized.ArtifactCandidates.Should().ContainSingle();
        normalized.ArtifactCandidates[0].RelativePath.Should().Be("00_baseline/context_osm.geojson");
        normalized.ArtifactCandidates[0].Order.Should().Be(0);
    }

    [Fact]
    public void BackslashSeparators_AreRejected_BecauseReturnedPathsMustBePosixRelative()
    {
        var exception = Failure(E4TestSupport.File(@"00_baseline\context_osm.geojson"));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidFileManifest);
        exception.FieldPath.Should().Be("files[0].path");
    }

    [Fact]
    public void DuplicatePath_IsRejected()
    {
        var exception = Failure(
            E4TestSupport.File("a/b.geojson"),
            E4TestSupport.File("a/b.geojson"));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidFileManifest);
        exception.FieldPath.Should().Be("files[1].path");
    }

    [Fact]
    public void DuplicatePathAcrossSeparatorStyles_IsRejected()
    {
        var exception = Failure(
            E4TestSupport.File("a/b.geojson"),
            E4TestSupport.File(@"a\b.geojson"));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidFileManifest);
    }

    [Fact]
    public void PathsDifferingOnlyByCase_AreDistinctUnderTheOrdinalPolicy()
    {
        var response = E4TestSupport.Response(files:
        [
            E4TestSupport.File("a/b.geojson"),
            E4TestSupport.File("A/B.geojson"),
        ]);

        var normalized = AiResultNormalizer.Normalize(response, E4TestSupport.Context());

        normalized.ArtifactCandidates.Should().HaveCount(2);
    }

    [Theory]
    [InlineData("../escape.png")]
    [InlineData("a/../../escape.png")]
    [InlineData("a\\..\\escape.png")]
    [InlineData("a/%2e%2e/escape.png")]
    [InlineData("a/%2E%2E%2Fescape.png")]
    [InlineData("/etc/passwd")]
    [InlineData(@"C:\Windows\system32\evil.png")]
    [InlineData(@"C:relative\evil.png")]
    [InlineData(@"\\server\share\evil.png")]
    [InlineData("//server/share/evil.png")]
    [InlineData("https://example.test/a.png")]
    [InlineData("file:///etc/passwd")]
    [InlineData("a\0b.png")]
    [InlineData("a\u0001b.png")]
    [InlineData("")]
    [InlineData("a/b/")]
    [InlineData("a/./b.png")]
    [InlineData("a//b.png")]
    public void UnsafePaths_AreRejected(string path)
    {
        var exception = Failure(E4TestSupport.File(path));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidFileManifest);
        exception.FieldPath.Should().Be("files[0].path");
    }

    [Fact]
    public void OversizedPath_IsRejectedAtTheSafetyBound()
    {
        var exception = Failure(E4TestSupport.File(new string('a', AiResultNormalizationLimits.MaxPathLength + 1)));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.SafetyLimitExceeded);
    }

    [Fact]
    public void OversizedPathSegment_IsRejectedAtTheSafetyBound()
    {
        var exception = Failure(E4TestSupport.File(new string('a', AiResultNormalizationLimits.MaxPathSegmentLength + 1)));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.SafetyLimitExceeded);
    }

    [Theory]
    [InlineData("not-a-media-type")]
    [InlineData("image/")]
    [InlineData("/png")]
    [InlineData("image/png; charset=utf-8")]
    [InlineData("image png")]
    [InlineData("")]
    public void InvalidMediaType_IsRejected(string mediaType)
    {
        var exception = Failure(E4TestSupport.File(mediaType: mediaType));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidFileManifest);
        exception.FieldPath.Should().Be("files[0].media_type");
    }

    [Fact]
    public void OversizedMediaType_IsRejectedAtTheSafetyBound()
    {
        var mediaType = "a/" + new string('b', AiResultNormalizationLimits.MaxMediaTypeLength);
        var exception = Failure(E4TestSupport.File(mediaType: mediaType));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.SafetyLimitExceeded);
    }

    [Fact]
    public void NegativeByteLength_IsRejected()
    {
        var exception = Failure(E4TestSupport.File(bytes: -1));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidFileManifest);
        exception.FieldPath.Should().Be("files[0].bytes");
    }

    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcde")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0")]
    [InlineData("")]
    public void InvalidShaLength_IsRejected(string sha256)
    {
        var exception = Failure(E4TestSupport.File(sha256: sha256));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidFileManifest);
        exception.FieldPath.Should().Be("files[0].sha256");
    }

    [Fact]
    public void UppercaseSha_IsRejected()
    {
        var exception = Failure(E4TestSupport.File(sha256: new string('A', 64)));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidFileManifest);
    }

    [Fact]
    public void NonHexadecimalSha_IsRejected()
    {
        var exception = Failure(E4TestSupport.File(sha256: new string('g', 64)));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidFileManifest);
    }

    [Fact]
    public void DuplicateMetadataEntries_AreRejected()
    {
        var file = E4TestSupport.File("a/b.geojson");
        var exception = Failure(file, file);

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidFileManifest);
    }

    [Fact]
    public void FileDirectoryCollision_IsRejected()
    {
        var exception = Failure(
            E4TestSupport.File("a/b"),
            E4TestSupport.File("a/b/c"));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidFileManifest);
        exception.FieldPath.Should().Be("files");
    }

    [Fact]
    public void PinnedFixtureManifest_IsAcceptedWithOrderPreserved()
    {
        var normalized = E4TestSupport.NormalizeNc01();

        normalized.ArtifactCandidates.Should().HaveCount(13);
        normalized.ArtifactCandidates.Select(c => c.Order).Should().Equal(Enumerable.Range(0, 13));
        normalized.ArtifactCandidates.Select(c => c.RelativePath).Should().OnlyContain(p => !p.StartsWith('/') && !p.Contains("..", StringComparison.Ordinal));
        normalized.ArtifactCandidates.Select(c => c.Sha256).Should().OnlyContain(s => s.Length == 64 && IsLowerHex(s));
    }

    private static bool IsLowerHex(string value) => value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    [Fact]
    public void ArtifactCandidates_AreMetadataOnly_NoStorageIdentity()
    {
        var normalized = E4TestSupport.NormalizeSampleSite();
        var type = typeof(AiArtifactCandidate);

        type.GetProperties().Select(p => p.Name).Should().BeEquivalentTo(
            "RelativePath", "MediaType", "ByteLength", "Sha256", "Order");
        type.GetProperties().Select(p => p.Name)
            .Should().NotContain(n => n.Contains("ObjectKey", StringComparison.Ordinal)
                || n.Contains("ArtifactId", StringComparison.Ordinal)
                || n.Contains("ProjectId", StringComparison.Ordinal)
                || n.Contains("Url", StringComparison.Ordinal)
                || n.Contains("Upload", StringComparison.Ordinal));
        normalized.ArtifactCandidates.Should().OnlyContain(c => c.ByteLength >= 0 && c.Sha256.Length == 64);
    }
}
