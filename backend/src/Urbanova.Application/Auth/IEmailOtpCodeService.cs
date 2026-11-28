namespace Urbanova.Application.Auth;

/// <summary>
/// Creates and verifies the 6-digit email OTP. The raw code lives only in memory and in the
/// delivered verification email — only an HMAC-SHA256 digest (keyed with the dedicated
/// EmailVerification:OtpHashKey pepper) is persisted, never the code itself.
/// </summary>
public interface IEmailOtpCodeService
{
    /// <summary>Creates a cryptographically random 6-digit code (000000–999999).</summary>
    string CreateCode();

    /// <summary>HMAC-SHA256 hex digest of the code using the configured pepper.</summary>
    string HashCode(string code);

    /// <summary>
    /// Fixed-time comparison of a candidate code against a stored digest. Returns false for a
    /// malformed digest instead of throwing.
    /// </summary>
    bool VerifyCode(string code, string codeHash);
}
