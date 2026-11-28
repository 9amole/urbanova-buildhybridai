using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Urbanova.Infrastructure.Auth;

namespace Urbanova.UnitTests;

/// <summary>
/// PR2 OTP crypto guard: codes are exactly six ASCII digits, hashes are HMAC-SHA256 with the
/// dedicated pepper (never a plain SHA-256 that a 6-digit brute force would defeat), and
/// verification is fixed-time and tolerant of malformed stored digests.
/// </summary>
public sealed class EmailOtpCodeServiceTests
{
    private const string Key = "unit-test-otp-hash-key-0123456789abcdef";

    private static EmailOtpCodeService Service(string key = Key) =>
        new(Options.Create(new EmailVerificationOptions { OtpHashKey = key }));

    [Fact]
    public void CreateCode_IsAlwaysExactlySixAsciiDigits()
    {
        var service = Service();
        for (var i = 0; i < 100; i++)
        {
            var code = service.CreateCode();
            code.Should().MatchRegex("^[0-9]{6}$");
        }
    }

    [Fact]
    public void HashCode_IsHmacSha256WithThePepper_NotPlainSha256()
    {
        const string code = "123456";
        var expected = Convert.ToHexString(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes(Key), Encoding.UTF8.GetBytes(code)))
            .ToLowerInvariant();
        var plain = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code))).ToLowerInvariant();

        Service().HashCode(code).Should().Be(expected);
        Service().HashCode(code).Should().NotBe(plain,
            "a bare SHA-256 of a 6-digit code is trivially brute-forceable from a leaked digest");
    }

    [Fact]
    public void HashCode_IsDeterministic_AndDependsOnThePepper()
    {
        var code = Service().CreateCode();
        Service().HashCode(code).Should().Be(Service().HashCode(code));
        Service("another-unit-test-otp-hash-key-0123456789")
            .HashCode(code).Should().NotBe(Service().HashCode(code));
    }

    [Fact]
    public void VerifyCode_AcceptsOnlyTheMatchingCode()
    {
        var service = Service();
        var code = service.CreateCode();
        var hash = service.HashCode(code);

        service.VerifyCode(code, hash).Should().BeTrue();
        service.VerifyCode(code == "000000" ? "000001" : "000000", hash).Should().BeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-hex")]
    [InlineData("abc")]
    public void VerifyCode_MalformedDigest_ReturnsFalse(string hash)
    {
        Service().VerifyCode("123456", hash).Should().BeFalse();
    }
}
