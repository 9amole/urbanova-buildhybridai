using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Urbanova.Application.Auth;

namespace Urbanova.Infrastructure.Auth;

/// <summary>
/// HMAC-SHA256 OTP hashing with the dedicated <see cref="EmailVerificationOptions.OtpHashKey"/>
/// pepper. A bare SHA-256 of a 6-digit code would be brute-forceable in microseconds from a
/// leaked digest, so the keyed construction (and a high-entropy pepper) is required.
/// Comparison uses <see cref="CryptographicOperations.FixedTimeEquals"/>.
/// </summary>
public sealed class EmailOtpCodeService(IOptions<EmailVerificationOptions> options) : IEmailOtpCodeService
{
    private readonly byte[] _key = Encoding.UTF8.GetBytes(options.Value.OtpHashKey);

    public string CreateCode() =>
        RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);

    public string HashCode(string code) =>
        Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(code)))
            .ToLowerInvariant();

    public bool VerifyCode(string code, string codeHash)
    {
        if (string.IsNullOrEmpty(codeHash))
            return false;

        byte[] expected;
        try
        {
            expected = Convert.FromHexString(codeHash);
        }
        catch (FormatException)
        {
            return false;
        }

        var actual = HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(code));
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}
