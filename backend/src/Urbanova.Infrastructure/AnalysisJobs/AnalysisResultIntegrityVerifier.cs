using System.Security.Cryptography;
using System.Text;

namespace Urbanova.Infrastructure.AnalysisJobs;

/// <summary>
/// Persistence-boundary integrity verification for stored pipeline result payloads. A payload is
/// served only when all four checks pass:
/// <list type="number">
/// <item>the stored hash is exactly 64 hexadecimal characters,</item>
/// <item>the payload re-encodes to strict UTF-8 (invalid UTF-16 sequences are never silently
/// replaced — a payload that cannot be re-encoded truthfully fails),</item>
/// <item>the re-encoded byte count equals the stored <c>SizeBytes</c>,</item>
/// <item>the SHA-256 digest of the re-encoded bytes equals the stored hash (compared with a
/// fixed-time comparison).</item>
/// </list>
/// Pure and static: no persistence, no DI registration, no exceptions for bad data (returns
/// <c>false</c>; the caller maps it to a safe internal error without exposing hash or payload).
/// </summary>
public static class AnalysisResultIntegrityVerifier
{
    /// <summary>Strict UTF-8 (no BOM); throws on invalid surrogate pairs instead of replacing them.</summary>
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Verifies the stored payload against its recorded hash and byte size.</summary>
    public static bool Verify(string? payloadJson, string? payloadHash, long sizeBytes)
    {
        if (payloadJson is null || payloadHash is null || sizeBytes < 0)
        {
            return false;
        }

        if (payloadHash.Length != 64 || !payloadHash.All(char.IsAsciiHexDigit))
        {
            return false;
        }

        byte[] payloadBytes;

        try
        {
            payloadBytes = StrictUtf8.GetBytes(payloadJson);
        }
        catch (EncoderFallbackException)
        {
            return false;
        }

        if (payloadBytes.LongLength != sizeBytes)
        {
            return false;
        }

        var expectedHash = Convert.FromHexString(payloadHash);
        var actualHash = SHA256.HashData(payloadBytes);
        return CryptographicOperations.FixedTimeEquals(expectedHash, actualHash);
    }
}
