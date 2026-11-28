using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Urbanova.Infrastructure.AnalysisJobs;

namespace Urbanova.UnitTests;

/// <summary>
/// Integrity-verifier tests for stored result payloads: hash shape, strict UTF-8 re-encoding,
/// byte-size equality and fixed-time digest comparison. Any single deviation must fail closed.
/// </summary>
public sealed class AnalysisResultIntegrityVerifierTests
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static (string Payload, string Hash, long Size) CreateValid(string payload)
    {
        var bytes = StrictUtf8.GetBytes(payload);
        return (payload, Convert.ToHexString(SHA256.HashData(bytes)), bytes.LongLength);
    }

    [Fact]
    public void ValidPayload_Verifies()
    {
        var (payload, hash, size) = CreateValid("""{"site_profile":{"site_id":"SITE-1"}}""");

        AnalysisResultIntegrityVerifier.Verify(payload, hash, size).Should().BeTrue();
    }

    [Fact]
    public void LowercaseHexHash_Verifies()
    {
        var (payload, hash, size) = CreateValid("{}");

        AnalysisResultIntegrityVerifier.Verify(payload, hash.ToLowerInvariant(), size).Should().BeTrue();
    }

    [Fact]
    public void EmptyPayload_WithEmptyDigestAndZeroSize_Verifies()
    {
        var (payload, hash, size) = CreateValid(string.Empty);

        AnalysisResultIntegrityVerifier.Verify(payload, hash, size).Should().BeTrue();
    }

    [Fact]
    public void MultiBytePayload_SizeIsMeasuredInUtf8Bytes()
    {
        var (payload, hash, size) = CreateValid("""{"note":"café — façade"}""");

        // Same string, wrong (character-count) size must fail; the byte-count size must pass.
        AnalysisResultIntegrityVerifier.Verify(payload, hash, payload.Length).Should().BeFalse();
        AnalysisResultIntegrityVerifier.Verify(payload, hash, size).Should().BeTrue();
    }

    [Fact]
    public void WrongHash_Fails()
    {
        var (payload, _, size) = CreateValid("{}");

        AnalysisResultIntegrityVerifier.Verify(payload, new string('a', 64), size).Should().BeFalse();
    }

    [Fact]
    public void WrongSize_Fails()
    {
        var (payload, hash, size) = CreateValid("{}");

        AnalysisResultIntegrityVerifier.Verify(payload, hash, size + 1).Should().BeFalse();
        AnalysisResultIntegrityVerifier.Verify(payload, hash, size - 1).Should().BeFalse();
    }

    [Theory]
    [InlineData("z")]
    [InlineData("0")]
    [InlineData(" ")]
    public void NonHexHash_Fails(string filler)
    {
        var (payload, _, size) = CreateValid("{}");

        AnalysisResultIntegrityVerifier.Verify(payload, new string(filler[0], 64), size).Should().BeFalse();
    }

    [Fact]
    public void ShortOrLongHash_Fails()
    {
        var (payload, hash, size) = CreateValid("{}");

        AnalysisResultIntegrityVerifier.Verify(payload, hash[..63], size).Should().BeFalse();
        AnalysisResultIntegrityVerifier.Verify(payload, hash + "0", size).Should().BeFalse();
    }

    [Fact]
    public void NullInputs_Fail()
    {
        var (payload, hash, size) = CreateValid("{}");

        AnalysisResultIntegrityVerifier.Verify(null, hash, size).Should().BeFalse();
        AnalysisResultIntegrityVerifier.Verify(payload, null, size).Should().BeFalse();
    }

    [Fact]
    public void NegativeSize_Fails()
    {
        var (payload, hash, _) = CreateValid("{}");

        AnalysisResultIntegrityVerifier.Verify(payload, hash, -1).Should().BeFalse();
    }

    [Fact]
    public void InvalidUtf16Payload_Fails()
    {
        // A lone high surrogate cannot be re-encoded as strict UTF-8. The digest/size are
        // computed from a LOSSY UTF-8 encoding (surrogate replaced), so an implementation that
        // silently replaces invalid sequences would accept this payload — the strict verifier
        // must fail closed instead.
        var payload = "{\"note\":\"\uD800\"}";
        var lossyBytes = Encoding.UTF8.GetBytes(payload);
        var hash = Convert.ToHexString(SHA256.HashData(lossyBytes));

        AnalysisResultIntegrityVerifier.Verify(payload, hash, lossyBytes.LongLength).Should().BeFalse();
    }

    [Fact]
    public void TamperedPayload_Fails_EvenWhenSizeIsAdjusted()
    {
        var (payload, hash, _) = CreateValid("""{"a":true}""");
        var tampered = payload.Replace("true", "false", StringComparison.Ordinal);
        var tamperedSize = StrictUtf8.GetByteCount(tampered);

        tamperedSize.Should().NotBe(StrictUtf8.GetByteCount(payload),
            "the tamper must change the byte count for the size check to be exercised");

        // Tampered content with a self-consistent size still fails the digest check…
        AnalysisResultIntegrityVerifier.Verify(tampered, hash, tamperedSize).Should().BeFalse();

        // …and the signed content with the tampered size fails the byte-count check.
        AnalysisResultIntegrityVerifier.Verify(payload, hash, tamperedSize).Should().BeFalse();
    }
}
