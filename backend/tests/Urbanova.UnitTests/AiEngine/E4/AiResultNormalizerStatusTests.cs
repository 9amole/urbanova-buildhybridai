using FluentAssertions;
using Urbanova.Application.AiEngine.Contract2;
using Urbanova.Application.AiEngine.Results;

namespace Urbanova.UnitTests.AiEngine.E4;

/// <summary>
/// E4 status policy: the three upstream literals are preserved, partial results are never upgraded, failed results
/// are normalized as failed (valid inside HTTP 200 per executable evidence) and never treated as usable, and no
/// AnalysisJob state or transition is produced.
/// </summary>
public sealed class AiResultNormalizerStatusTests
{
    [Fact]
    public void Succeeded_IsAccepted_AndMarkedSuccessful()
    {
        var response = E4TestSupport.Response(AiContractAnalysisStatus.Succeeded);

        var normalized = AiResultNormalizer.Normalize(response, E4TestSupport.Context());

        normalized.Status.Should().Be(AiNormalizedResultStatus.Succeeded);
        normalized.IsSuccessful.Should().BeTrue();
        normalized.HasUsableResult.Should().BeTrue();
        normalized.DesignStatuses.Should().Equal(AiNormalizedResultStatus.Succeeded);
    }

    [Fact]
    public void PartiallySucceeded_IsAccepted_WithoutUpgrade()
    {
        var normalized = E4TestSupport.NormalizeNc01();

        normalized.Status.Should().Be(AiNormalizedResultStatus.PartiallySucceeded);
        normalized.IsSuccessful.Should().BeFalse();
        normalized.HasUsableResult.Should().BeTrue();
    }

    [Fact]
    public void Failed_IsNormalizedAsFailed_AndNeverUsable()
    {
        // Executable evidence (urbanova/engine/api.py) produces status "failed" when every design failed; the service
        // still returns HTTP 200 with the AnalyseResponse envelope, so this is a valid normalized result, not a throw.
        var response = E4TestSupport.Response(
            AiContractAnalysisStatus.Failed,
            designs: [E4TestSupport.Design("failed")]);

        var normalized = AiResultNormalizer.Normalize(response, E4TestSupport.Context());

        normalized.Status.Should().Be(AiNormalizedResultStatus.Failed);
        normalized.IsSuccessful.Should().BeFalse();
        normalized.HasUsableResult.Should().BeFalse();
        normalized.DesignStatuses.Should().Equal(AiNormalizedResultStatus.Failed);
    }

    [Fact]
    public void SucceededWithNonSucceededDesign_IsRejected()
    {
        var response = E4TestSupport.Response(
            AiContractAnalysisStatus.Succeeded,
            designs: [E4TestSupport.Design("partially_succeeded")]);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidStatus);
        exception.FieldPath.Should().Be("result.status");
    }

    [Fact]
    public void FailedWithNonFailedDesign_IsRejected()
    {
        var response = E4TestSupport.Response(
            AiContractAnalysisStatus.Failed,
            designs: [E4TestSupport.Design("partially_succeeded")]);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidStatus);
    }

    [Fact]
    public void PartiallySucceededWithAllSucceededDesigns_IsRejected()
    {
        var response = E4TestSupport.Response(
            AiContractAnalysisStatus.PartiallySucceeded,
            designs: [E4TestSupport.Design("succeeded")]);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidStatus);
    }

    [Fact]
    public void PartiallySucceededWithAllFailedDesigns_IsRejected()
    {
        var response = E4TestSupport.Response(
            AiContractAnalysisStatus.PartiallySucceeded,
            designs: [E4TestSupport.Design("failed")]);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidStatus);
    }

    [Fact]
    public void MixedDesigns_WithPartiallySucceededStatus_IsAccepted()
    {
        var response = E4TestSupport.Response(
            AiContractAnalysisStatus.PartiallySucceeded,
            designs:
            [
                E4TestSupport.Design("succeeded", id: "baseline", kind: "baseline"),
                E4TestSupport.Design("failed", id: "alt", kind: "alternative", name: "Alternative"),
            ]);

        var normalized = AiResultNormalizer.Normalize(response, E4TestSupport.Context());

        normalized.Status.Should().Be(AiNormalizedResultStatus.PartiallySucceeded);
        normalized.DesignStatuses.Should().Equal(
            AiNormalizedResultStatus.Succeeded,
            AiNormalizedResultStatus.Failed);
    }

    [Fact]
    public void UndefinedStatus_IsRejected()
    {
        var response = E4TestSupport.Response();
        response.Result.Status = (AiContractAnalysisStatus)99;

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidStatus);
        exception.FieldPath.Should().Be("result.status");
    }

    [Fact]
    public void UndefinedDesignStatus_IsRejected()
    {
        var response = E4TestSupport.Response(
            AiContractAnalysisStatus.PartiallySucceeded,
            designs: [E4TestSupport.Design("unknown")]);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidStatus);
        exception.FieldPath.Should().Be("result.designs[0].status");
    }

    [Fact]
    public void EmptyDesigns_IsRejected_BecauseTheEngineAlwaysEmitsAtLeastOneDesignResult()
    {
        var response = E4TestSupport.Response(designs: []);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidScientificSection);
        exception.FieldPath.Should().Be("result.designs");
    }

    [Fact]
    public void NoAnalysisJobStateOrTransition_IsProduced()
    {
        var normalized = E4TestSupport.NormalizeSampleSite();
        var type = typeof(AiNormalizedAnalysisResult);

        type.GetProperties().Select(p => p.Name).Should().NotContain(n => n.Contains("AnalysisJob", StringComparison.Ordinal));
        type.GetProperties().Select(p => p.PropertyType.FullName ?? string.Empty)
            .Should().NotContain(n => n.Contains("AnalysisJob", StringComparison.Ordinal));
        normalized.Status.Should().Be(AiNormalizedResultStatus.PartiallySucceeded);
        typeof(AiNormalizedResultStatus).IsEnum.Should().BeTrue();
    }
}
