using System.Text.Json;
using FluentAssertions;
using Urbanova.Application.AiEngine.Contract2;
using Urbanova.Application.AiEngine.Results;
using Urbanova.UnitTests.AiEngine.E3;

namespace Urbanova.UnitTests.AiEngine.E4;

/// <summary>
/// E4 pinned-fixture normalization: both upstream positive fixtures normalize, identity and status are preserved,
/// scientific sections stay readable, warnings/limitations and artifact metadata match the fixture, timings are
/// preserved, and normalization is deterministic.
/// </summary>
public sealed class AiResultNormalizerFixtureTests
{
    [Fact]
    public void SampleSite_NormalizesSuccessfully_AndPreservesIdentityAndStatus()
    {
        using var fixture = JsonDocument.Parse(E3TestSupport.ReadFixtureBytes(E3TestSupport.ResponseSampleSite));
        var source = fixture.RootElement;
        var sourceResult = source.GetProperty("result");

        var normalized = E4TestSupport.NormalizeSampleSite();

        normalized.JobId.Should().Be(E3TestSupport.SampleSiteJob.ToLowerInvariant());
        normalized.RequestId.Should().Be(E3TestSupport.SampleSiteRequestId);
        normalized.ContractVersion.Should().Be(AiContract2.ContractVersion);
        normalized.EngineVersion.Should().Be(sourceResult.GetProperty("engine_version").GetString());
        normalized.AnalysisVersion.Should().Be(sourceResult.GetProperty("analysis_version").GetString());
        normalized.InputFingerprint.Should().Be(sourceResult.GetProperty("input_fingerprint").GetString());
        normalized.GeneratedAtRaw.Should().Be(sourceResult.GetProperty("generated_at").GetString());
        normalized.UsageContext.Should().Be(AiNormalizedUsageContext.NonCommercialEvaluation);
        normalized.Status.Should().Be(AiNormalizedResultStatus.PartiallySucceeded);
        normalized.IsSuccessful.Should().BeFalse();
        normalized.HasUsableResult.Should().BeTrue();
        normalized.DesignStatuses.Should().Equal(
            AiNormalizedResultStatus.PartiallySucceeded,
            AiNormalizedResultStatus.PartiallySucceeded);
    }

    [Fact]
    public void Nc01_NormalizesSuccessfully_AndPreservesIdentityAndStatus()
    {
        using var fixture = JsonDocument.Parse(E3TestSupport.ReadFixtureBytes(E3TestSupport.ResponseNc01));
        var sourceResult = fixture.RootElement.GetProperty("result");

        var normalized = E4TestSupport.NormalizeNc01();

        normalized.JobId.Should().Be(E3TestSupport.Nc01Job.ToLowerInvariant());
        normalized.RequestId.Should().Be(E3TestSupport.Nc01RequestId);
        normalized.EngineVersion.Should().Be(sourceResult.GetProperty("engine_version").GetString());
        normalized.AnalysisVersion.Should().Be(sourceResult.GetProperty("analysis_version").GetString());
        normalized.InputFingerprint.Should().Be(sourceResult.GetProperty("input_fingerprint").GetString());
        normalized.Status.Should().Be(AiNormalizedResultStatus.PartiallySucceeded);
        normalized.HasUsableResult.Should().BeTrue();
        normalized.DesignStatuses.Should().HaveCount(2).And.OnlyContain(s => s == AiNormalizedResultStatus.PartiallySucceeded);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PinnedFixtures_PreserveScientificSectionsAndWarningsAndLimitations(bool nc01)
    {
        var relativePath = nc01 ? E3TestSupport.ResponseNc01 : E3TestSupport.ResponseSampleSite;
        using var fixture = JsonDocument.Parse(E3TestSupport.ReadFixtureBytes(relativePath));
        var sourceResult = fixture.RootElement.GetProperty("result");

        var normalized = nc01 ? E4TestSupport.NormalizeNc01() : E4TestSupport.NormalizeSampleSite();

        normalized.Designs.Should().HaveSameCount(sourceResult.GetProperty("designs").EnumerateArray());
        normalized.Datasets.Should().HaveSameCount(sourceResult.GetProperty("datasets").EnumerateArray());
        normalized.ProviderRequests.Should().HaveSameCount(sourceResult.GetProperty("provider_requests").EnumerateArray());

        for (var index = 0; index < normalized.Designs.Count; index++)
        {
            JsonElement.DeepEquals(
                normalized.Designs[index],
                sourceResult.GetProperty("designs")[index]).Should().BeTrue();
        }

        for (var index = 0; index < normalized.Datasets.Count; index++)
        {
            JsonElement.DeepEquals(
                normalized.Datasets[index],
                sourceResult.GetProperty("datasets")[index]).Should().BeTrue();
        }

        JsonElement.DeepEquals(normalized.Comparison!.Value, sourceResult.GetProperty("comparison")).Should().BeTrue();

        normalized.Warnings.Should().Equal(sourceResult.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()!));
        normalized.Limitations.Should().Equal(sourceResult.GetProperty("limitations").EnumerateArray().Select(l => l.GetString()!));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PinnedFixtures_ArtifactCandidatesMatchFixtureMetadata(bool nc01)
    {
        var relativePath = nc01 ? E3TestSupport.ResponseNc01 : E3TestSupport.ResponseSampleSite;
        using var fixture = JsonDocument.Parse(E3TestSupport.ReadFixtureBytes(relativePath));
        var files = fixture.RootElement.GetProperty("files").EnumerateArray().ToArray();

        var normalized = nc01 ? E4TestSupport.NormalizeNc01() : E4TestSupport.NormalizeSampleSite();

        normalized.ArtifactCandidates.Should().HaveCount(files.Length);
        for (var index = 0; index < files.Length; index++)
        {
            var candidate = normalized.ArtifactCandidates[index];
            candidate.Order.Should().Be(index);
            candidate.RelativePath.Should().Be(files[index].GetProperty("path").GetString());
            candidate.MediaType.Should().Be(files[index].GetProperty("media_type").GetString());
            candidate.ByteLength.Should().Be(files[index].GetProperty("bytes").GetInt64());
            candidate.Sha256.Should().Be(files[index].GetProperty("sha256").GetString());
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PinnedFixtures_TimingsPreservedWithoutDerivedMeaning(bool nc01)
    {
        var relativePath = nc01 ? E3TestSupport.ResponseNc01 : E3TestSupport.ResponseSampleSite;
        using var fixture = JsonDocument.Parse(E3TestSupport.ReadFixtureBytes(relativePath));
        var timings = fixture.RootElement.GetProperty("timings");

        var normalized = nc01 ? E4TestSupport.NormalizeNc01() : E4TestSupport.NormalizeSampleSite();

        normalized.Timings.TotalSeconds.Should().Be(timings.GetProperty("total_s").GetDouble());
        normalized.Timings.Modules.Should().HaveCount(timings.GetProperty("modules").EnumerateObject().Count());
    }

    [Fact]
    public void Normalization_IsDeterministic_ForIdenticalInputAndContext()
    {
        var first = E4TestSupport.NormalizeSampleSite();
        var second = E4TestSupport.NormalizeSampleSite();

        AssertSemanticallyEquivalent(first, second);
    }

    [Fact]
    public void RetainedJsonElements_RemainReadableAfterTheSourceDocumentIsDisposed()
    {
        AiNormalizedAnalysisResult normalized;
        using (var document = JsonDocument.Parse(E3TestSupport.ReadFixtureBytes(E3TestSupport.ResponseSampleSite)))
        {
            var response = document.RootElement.Deserialize<AiContractAnalyseResponse>(
                Urbanova.Infrastructure.AiEngine.AiContract2Json.StrictResponseOptions)!;
            normalized = AiResultNormalizer.Normalize(response, E4TestSupport.Context());
        }

        normalized.Designs[0].GetProperty("design_id").GetString().Should().Be("baseline");
        normalized.Designs[0].GetProperty("metrics").GetArrayLength().Should().BePositive();
        normalized.Datasets[0].GetProperty("id").GetString().Should().StartWith("dst_");
        normalized.ProviderRequests[0].GetProperty("provider").GetString().Should().Be("open_meteo_archive");
        normalized.Comparison!.Value.GetProperty("baseline_id").GetString().Should().Be("baseline");
        normalized.Designs[0].GetRawText().Should().NotBeEmpty();
    }

    [Fact]
    public void JsonElementRetention_DoesNotShareTheTransportDocument()
    {
        // Two independent parses produce independent normalized graphs; mutating the transport cannot affect either.
        using var firstDocument = JsonDocument.Parse(E3TestSupport.ReadFixtureBytes(E3TestSupport.ResponseSampleSite));
        using var secondDocument = JsonDocument.Parse(E3TestSupport.ReadFixtureBytes(E3TestSupport.ResponseSampleSite));

        var first = AiResultNormalizer.Normalize(
            firstDocument.RootElement.Deserialize<AiContractAnalyseResponse>(
                Urbanova.Infrastructure.AiEngine.AiContract2Json.StrictResponseOptions)!,
            E4TestSupport.Context());
        var second = AiResultNormalizer.Normalize(
            secondDocument.RootElement.Deserialize<AiContractAnalyseResponse>(
                Urbanova.Infrastructure.AiEngine.AiContract2Json.StrictResponseOptions)!,
            E4TestSupport.Context());

        AssertSemanticallyEquivalent(first, second);
        first.Designs[0].GetRawText().Should().Be(second.Designs[0].GetRawText());
    }

    internal static void AssertSemanticallyEquivalent(AiNormalizedAnalysisResult first, AiNormalizedAnalysisResult second)
    {
        second.JobId.Should().Be(first.JobId);
        second.RequestId.Should().Be(first.RequestId);
        second.ContractVersion.Should().Be(first.ContractVersion);
        second.EngineVersion.Should().Be(first.EngineVersion);
        second.AnalysisVersion.Should().Be(first.AnalysisVersion);
        second.InputFingerprint.Should().Be(first.InputFingerprint);
        second.GeneratedAt.Should().Be(first.GeneratedAt);
        second.GeneratedAtRaw.Should().Be(first.GeneratedAtRaw);
        second.UsageContext.Should().Be(first.UsageContext);
        second.Status.Should().Be(first.Status);
        second.IsSuccessful.Should().Be(first.IsSuccessful);
        second.HasUsableResult.Should().Be(first.HasUsableResult);
        second.DesignStatuses.Should().Equal(first.DesignStatuses);
        second.Warnings.Should().Equal(first.Warnings);
        second.Limitations.Should().Equal(first.Limitations);
        second.Timings.TotalSeconds.Should().Be(first.Timings.TotalSeconds);
        second.Timings.Modules.Select(m => (m.Name, m.Seconds)).Should().Equal(first.Timings.Modules.Select(m => (m.Name, m.Seconds)));

        second.Designs.Should().HaveCount(first.Designs.Count);
        for (var index = 0; index < first.Designs.Count; index++)
        {
            JsonElement.DeepEquals(second.Designs[index], first.Designs[index]).Should().BeTrue();
        }

        second.Datasets.Should().HaveCount(first.Datasets.Count);
        for (var index = 0; index < first.Datasets.Count; index++)
        {
            JsonElement.DeepEquals(second.Datasets[index], first.Datasets[index]).Should().BeTrue();
        }

        second.ProviderRequests.Should().HaveCount(first.ProviderRequests.Count);
        for (var index = 0; index < first.ProviderRequests.Count; index++)
        {
            JsonElement.DeepEquals(second.ProviderRequests[index], first.ProviderRequests[index]).Should().BeTrue();
        }

        JsonElement.DeepEquals(second.Comparison!.Value, first.Comparison!.Value).Should().BeTrue();

        second.ArtifactCandidates.Should().HaveCount(first.ArtifactCandidates.Count);
        for (var index = 0; index < first.ArtifactCandidates.Count; index++)
        {
            var a = first.ArtifactCandidates[index];
            var b = second.ArtifactCandidates[index];
            (b.RelativePath, b.MediaType, b.ByteLength, b.Sha256, b.Order)
                .Should().Be((a.RelativePath, a.MediaType, a.ByteLength, a.Sha256, a.Order));
        }
    }
}
