using FluentAssertions;
using Urbanova.Application.Storage;

namespace Urbanova.UnitTests;

/// <summary>
/// B5: object keys are server-generated, canonical and always tenant/project scoped. A caller's
/// display file name never becomes a path, and a persisted key can only be rehydrated in its
/// exact canonical form.
/// </summary>
public sealed class ArtifactObjectKeyTests
{
    private static readonly Guid TenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ProjectId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid ArtifactId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private static ArtifactScope Scope => ArtifactScope.Create(TenantId, ProjectId);

    private static ArtifactObjectKey Key(ArtifactKind kind = ArtifactKind.AnalysisOutput, string? extension = ".json") =>
        ArtifactObjectKey.For(Scope, kind, ArtifactId, extension);

    [Fact]
    public void For_BuildsTheCanonicalTenantProjectLayout()
    {
        var key = Key();

        key.Value.Should().Be(
            $"tenants/{TenantId:N}/projects/{ProjectId:N}/analysis-output/{ArtifactId:N}.json");
        key.TenantId.Should().Be(TenantId);
        key.ProjectId.Should().Be(ProjectId);
        key.ArtifactId.Should().Be(ArtifactId);
        key.Kind.Should().Be(ArtifactKind.AnalysisOutput);
        key.Extension.Should().Be(".json");
        key.Name.Should().Be($"{ArtifactId:N}.json");
    }

    [Theory]
    [InlineData(ArtifactKind.AnalysisOutput, "analysis-output")]
    [InlineData(ArtifactKind.Report, "report")]
    [InlineData(ArtifactKind.GeneratedFile, "generated-file")]
    [InlineData(ArtifactKind.OcrArtifact, "ocr-artifact")]
    [InlineData(ArtifactKind.Image, "image")]
    [InlineData(ArtifactKind.ExportedDocument, "exported-document")]
    [InlineData(ArtifactKind.AiArtifact, "ai-artifact")]
    public void KindSegment_CoversEveryRequiredArtifactFamily(ArtifactKind kind, string segment)
    {
        ArtifactObjectKey.KindSegment(kind).Should().Be(segment);
        ArtifactObjectKey.TryParseKindSegment(segment, out var parsed).Should().BeTrue();
        parsed.Should().Be(kind);
    }

    [Fact]
    public void TryParseKindSegment_RejectsUnknownSegments()
    {
        ArtifactObjectKey.TryParseKindSegment("unknown", out _).Should().BeFalse();
        ArtifactObjectKey.TryParseKindSegment(null, out _).Should().BeFalse();
    }

    [Fact]
    public void For_NormalizesExtensionCaseAndLeadingDot()
    {
        Key(extension: "JSON").Extension.Should().Be(".json");
        Key(extension: ".JSON").Extension.Should().Be(".json");
        Key(extension: "json").Value.Should().EndWith(".json");
        Key(extension: null).Extension.Should().BeEmpty();
        Key(extension: "   ").Extension.Should().BeEmpty();
    }

    [Theory]
    [InlineData("..")]
    [InlineData(".tar.gz")]
    [InlineData(".js_on")]
    [InlineData(".json/x")]
    [InlineData(".12345678901234567")]
    public void For_RejectsInvalidExtensions(string extension)
    {
        var act = () => Key(extension: extension);

        act.Should().Throw<ArtifactStorageException>()
            .Which.ErrorCode.Should().Be(ArtifactStorageErrorCodes.InvalidObjectKey);
    }

    [Fact]
    public void For_RejectsEmptyTenantOrProjectScope()
    {
        var emptyTenant = () => ArtifactObjectKey.For(default, ArtifactKind.Report, ArtifactId);
        var emptyProject = () => ArtifactObjectKey.For(
            ArtifactScope.Create(TenantId, Guid.Empty), ArtifactKind.Report, ArtifactId);

        emptyTenant.Should().Throw<ArtifactStorageException>()
            .Which.ErrorCode.Should().Be(ArtifactStorageErrorCodes.InvalidScope);
        emptyProject.Should().Throw<ArtifactStorageException>()
            .Which.ErrorCode.Should().Be(ArtifactStorageErrorCodes.InvalidScope);
    }

    [Fact]
    public void For_RejectsEmptyArtifactIdAndUnknownKind()
    {
        var emptyId = () => ArtifactObjectKey.For(Scope, ArtifactKind.Report, Guid.Empty);
        var unknownKind = () => ArtifactObjectKey.For(Scope, (ArtifactKind)999, ArtifactId);

        emptyId.Should().Throw<ArtifactStorageException>()
            .Which.ErrorCode.Should().Be(ArtifactStorageErrorCodes.InvalidRequest);
        unknownKind.Should().Throw<ArtifactStorageException>()
            .Which.ErrorCode.Should().Be(ArtifactStorageErrorCodes.InvalidRequest);
    }

    [Fact]
    public void Parse_RoundTripsTheGeneratedKey()
    {
        var generated = Key(ArtifactKind.Image, ".png");

        var parsed = ArtifactObjectKey.Parse(generated.Value);

        parsed.Should().Be(generated);
        parsed.Value.Should().Be(generated.Value);
        parsed.Kind.Should().Be(ArtifactKind.Image);
        parsed.Extension.Should().Be(".png");
    }

    [Fact]
    public void Parse_AcceptsAKeyWithoutExtension()
    {
        var generated = Key(ArtifactKind.GeneratedFile, null);

        ArtifactObjectKey.Parse(generated.Value).Should().Be(generated);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("tenants")]
    [InlineData("tenant/11111111111111111111111111111111/projects/22222222222222222222222222222222/report/33333333333333333333333333333333.json")]
    [InlineData("tenants/../projects/22222222222222222222222222222222/report/33333333333333333333333333333333.json")]
    [InlineData("tenants/11111111111111111111111111111111/projects/22222222222222222222222222222222/report/33333333333333333333333333333333.json/extra")]
    [InlineData("tenants/11111111111111111111111111111111/projects/22222222222222222222222222222222/unknown/33333333333333333333333333333333.json")]
    [InlineData("tenants/11111111111111111111111111111111/projects/22222222222222222222222222222222/report/not-a-guid.json")]
    [InlineData("tenants/11111111-1111-1111-1111-111111111111/projects/22222222222222222222222222222222/report/33333333333333333333333333333333.json")]
    [InlineData("tenants/11111111111111111111111111111111/projects/22222222222222222222222222222222/report/33333333333333333333333333333333.JSON")]
    [InlineData("tenants/11111111111111111111111111111111/projects/22222222222222222222222222222222/report/33333333333333333333333333333333.json ")]
    [InlineData("tenants/11111111111111111111111111111111\\projects/22222222222222222222222222222222/report/33333333333333333333333333333333.json")]
    [InlineData("tenants/11111111111111111111111111111111//projects/22222222222222222222222222222222/report/33333333333333333333333333333333.json")]
    public void Parse_RejectsNonCanonicalOrUnsafeKeys(string value)
    {
        var act = () => ArtifactObjectKey.Parse(value);

        act.Should().Throw<ArtifactStorageException>()
            .Which.ErrorCode.Should().Be(ArtifactStorageErrorCodes.InvalidObjectKey);
    }

    [Fact]
    public void EqualityAndHashCode_AreBasedOnTheCanonicalValue()
    {
        var first = Key();
        var second = ArtifactObjectKey.Parse(first.Value);
        var third = Key(ArtifactKind.Report);

        first.Equals(second).Should().BeTrue();
        first.GetHashCode().Should().Be(second.GetHashCode());
        first.Equals(third).Should().BeFalse();
        first.ToString().Should().Be(first.Value);
    }
}
