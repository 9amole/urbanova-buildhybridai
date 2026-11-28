namespace Urbanova.Application.Auth;

/// <summary>
/// Application-level auth failure. Api maps <see cref="ErrorCode"/> to HTTP status;
/// the message is safe to return (no internals).
/// Codes: EMAIL_TAKEN (202 neutral, enumeration-safe), INVALID_CREDENTIALS (401),
/// INVALID_REFRESH_TOKEN (401), ACCOUNT_LOCKED (423), REGISTRATION_INVALID (400),
/// VERIFICATION_INVALID (400 — identical for unknown, expired and consumed tokens),
/// RESET_INVALID (400 — identical for unknown, expired, consumed, invalidated or otherwise
/// unusable password-reset tokens).
/// </summary>
public sealed class AuthException : Exception
{
    public string ErrorCode { get; }

    public AuthException(string errorCode, string message)
        : base(message)
    {
        ErrorCode = errorCode;
    }

    /// <summary>Preserves the causal chain when mapping a lower-level failure.</summary>
    public AuthException(string errorCode, string message, Exception inner)
        : base(message, inner)
    {
        ErrorCode = errorCode;
    }
}
