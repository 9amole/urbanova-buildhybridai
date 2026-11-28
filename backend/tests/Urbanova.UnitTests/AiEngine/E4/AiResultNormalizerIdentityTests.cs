using FluentAssertions;
using Urbanova.Application.AiEngine.Results;
using Urbanova.UnitTests.AiEngine.E3;

namespace Urbanova.UnitTests.AiEngine.E4;

/// <summary>
/// E4 identity and correlation invariants. Correlation is enforced against the .NET-owned context, never against
/// values echoed by the Engine, and the independently supplied fingerprint path is exercised explicitly.
/// </summary>
public sealed class AiResultNormalizerIdentityTests
{
    [Fact]
    public void JobMismatch_Fails()
    {
        var response = E4TestSupport.Response();
        var context = E4TestSupport.Context(jobId: Guid.Parse("11111111-2222-3333-4444-555555555555"));

        var exception = Assert.Throws<AiResultNormalizationException>(() => AiResultNormalizer.Normalize(response, context));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.CorrelationMismatch);
        exception.FieldPath.Should().Be("job_id");
    }

    [Fact]
    public void MalformedJobId_Fails()
    {
        var response = E4TestSupport.Response(jobId: "not-a-guid");

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.CorrelationMismatch);
        exception.FieldPath.Should().Be("job_id");
    }

    [Fact]
    public void RequestIdMismatch_Fails()
    {
        var response = E4TestSupport.Response();

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context(requestId: "other-request")));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.CorrelationMismatch);
        exception.FieldPath.Should().Be("result.request_id");
    }

    [Fact]
    public void MissingResultRequestId_Fails()
    {
        var response = E4TestSupport.Response();
        response.Result.RequestId = null;

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.CorrelationMismatch);
    }

    [Fact]
    public void EnvelopeAndResultContractVersionMismatch_Fails()
    {
        var response = E4TestSupport.Response(resultContractVersion: "3.0");

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.UnsupportedContractVersion);
        exception.FieldPath.Should().Be("result.contract_version");
    }

    [Fact]
    public void UnsupportedEnvelopeContractVersion_Fails()
    {
        var response = E4TestSupport.Response(contractVersion: "1.0");

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.UnsupportedContractVersion);
        exception.FieldPath.Should().Be("contract_version");
    }

    [Fact]
    public void UnsupportedExpectedContractVersion_Fails()
    {
        var response = E4TestSupport.Response();
        var context = new AiResultNormalizationContext
        {
            ExpectedTenantId = E3TestSupport.Tenant,
            ExpectedJobId = E4TestSupport.SampleSiteJob,
            ExpectedRequestId = E3TestSupport.SampleSiteRequestId,
            ExpectedContractVersion = "3.0",
        };

        var exception = Assert.Throws<AiResultNormalizationException>(() => AiResultNormalizer.Normalize(response, context));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.UnsupportedContractVersion);
        exception.FieldPath.Should().Be("context.expectedContractVersion");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyEngineVersion_Fails(string engineVersion)
    {
        var response = E4TestSupport.Response(engineVersion: engineVersion);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidIdentity);
        exception.FieldPath.Should().Be("result.engine_version");
    }

    [Fact]
    public void EmptyAnalysisVersion_Fails()
    {
        var response = E4TestSupport.Response(analysisVersion: string.Empty);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidIdentity);
        exception.FieldPath.Should().Be("result.analysis_version");
    }

    [Fact]
    public void OversizedEngineVersion_FailsAtTheSafetyBound()
    {
        var response = E4TestSupport.Response(engineVersion: new string('v', AiResultNormalizationLimits.MaxEngineVersionLength + 1));

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.SafetyLimitExceeded);
        exception.FieldPath.Should().Be("result.engine_version");
    }

    [Theory]
    [InlineData("0123456789ABCDEF")]
    [InlineData("0123456789abcde")]
    [InlineData("0123456789abcdef0")]
    [InlineData("0123456789abcdeg")]
    [InlineData("")]
    public void InvalidFingerprintFormat_Fails(string fingerprint)
    {
        var response = E4TestSupport.Response(inputFingerprint: fingerprint);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidFingerprint);
        exception.FieldPath.Should().Be("result.input_fingerprint");
    }

    [Fact]
    public void IndependentlySuppliedExpectedFingerprint_MustMatchExactly()
    {
        var response = E4TestSupport.Response(inputFingerprint: "0123456789abcdef");
        var context = E4TestSupport.Context(expectedFingerprint: "fedcba9876543210");

        var exception = Assert.Throws<AiResultNormalizationException>(() => AiResultNormalizer.Normalize(response, context));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidFingerprint);
        exception.FieldPath.Should().Be("result.input_fingerprint");
    }

    [Fact]
    public void IndependentlySuppliedExpectedFingerprint_MatchSucceeds()
    {
        var response = E4TestSupport.Response(inputFingerprint: "0123456789abcdef");
        var context = E4TestSupport.Context(expectedFingerprint: "0123456789abcdef");

        var normalized = AiResultNormalizer.Normalize(response, context);

        normalized.InputFingerprint.Should().Be("0123456789abcdef");
    }

    [Fact]
    public void MalformedExpectedFingerprint_Fails()
    {
        var response = E4TestSupport.Response();
        var context = E4TestSupport.Context(expectedFingerprint: "NOT-A-FINGERPRINT");

        var exception = Assert.Throws<AiResultNormalizationException>(() => AiResultNormalizer.Normalize(response, context));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidFingerprint);
        exception.FieldPath.Should().Be("context.expectedInputFingerprint");
    }

    [Theory]
    [InlineData("2026-11-24 12:04:03+00:00")]
    [InlineData("2026-11-24T12:04:03")]
    [InlineData("not-a-date")]
    [InlineData("")]
    public void InvalidGeneratedTimestamp_Fails(string generatedAt)
    {
        var response = E4TestSupport.Response(generatedAt: generatedAt);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidGeneratedTimestamp);
        exception.FieldPath.Should().Be("result.generated_at");
    }

    [Theory]
    [InlineData("2026-11-24T12:04:03+00:00")]
    [InlineData("2026-11-24T12:04:03Z")]
    [InlineData("2026-11-24T12:04:03.123+02:00")]
    public void OffsetAwareGeneratedTimestamp_IsAccepted(string generatedAt)
    {
        var response = E4TestSupport.Response(generatedAt: generatedAt);

        var normalized = AiResultNormalizer.Normalize(response, E4TestSupport.Context());

        normalized.GeneratedAtRaw.Should().Be(generatedAt);
        normalized.GeneratedAt.Year.Should().Be(2026);
    }

    [Fact]
    public void FutureTimestamp_IsAccepted_BecauseNoEvidenceBackedClockRuleExists()
    {
        // Pinned executable evidence does not compare generated_at to a clock; E4 must not invent a policy and must not
        // read DateTime.UtcNow inside the pure normalizer.
        var response = E4TestSupport.Response(generatedAt: "2999-01-01T00:00:00+00:00");

        var normalized = AiResultNormalizer.Normalize(response, E4TestSupport.Context());

        normalized.GeneratedAt.Year.Should().Be(2999);
    }

    [Fact]
    public void InvalidTenantInContext_Fails()
    {
        var response = E4TestSupport.Response();
        var context = new AiResultNormalizationContext
        {
            ExpectedTenantId = "invalid tenant!",
            ExpectedJobId = E4TestSupport.SampleSiteJob,
            ExpectedRequestId = E3TestSupport.SampleSiteRequestId,
        };

        var exception = Assert.Throws<AiResultNormalizationException>(() => AiResultNormalizer.Normalize(response, context));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidIdentity);
        exception.FieldPath.Should().Be("context.expectedTenantId");
    }

    [Fact]
    public void EmptyExpectedJobId_Fails()
    {
        var response = E4TestSupport.Response();
        var context = new AiResultNormalizationContext
        {
            ExpectedTenantId = E3TestSupport.Tenant,
            ExpectedJobId = Guid.Empty,
            ExpectedRequestId = E3TestSupport.SampleSiteRequestId,
        };

        var exception = Assert.Throws<AiResultNormalizationException>(() => AiResultNormalizer.Normalize(response, context));

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidIdentity);
        exception.FieldPath.Should().Be("context.expectedJobId");
    }

    [Fact]
    public void OutputPrefixClaim_IsCheckedButNotAuthoritative()
    {
        var response = E4TestSupport.Response();
        var expectedPrefix = $"tenants/{E3TestSupport.Tenant}/jobs/{E4TestSupport.SampleSiteJob:D}";
        var accepted = AiResultNormalizer.Normalize(response, E4TestSupport.Context(expectedOutputPrefix: expectedPrefix));
        accepted.JobId.Should().Be(E4TestSupport.SampleSiteJob.ToString("D"));

        var context = E4TestSupport.Context(expectedOutputPrefix: $"tenants/other/jobs/{E4TestSupport.SampleSiteJob:D}");
        var exception = Assert.Throws<AiResultNormalizationException>(() => AiResultNormalizer.Normalize(response, context));
        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidIdentity);
        exception.FieldPath.Should().Be("context.expectedOutputPrefix");
    }
}
