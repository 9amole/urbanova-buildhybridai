using Urbanova.Application.Companies;

namespace Urbanova.Application.Auth;

/// <summary>Auth DTOs. Controllers map these 1:1 — never expose Identity or EF types.</summary>
public sealed record RegisterRequest(string Email, string Password, string? DisplayName, Guid? CompanyId = null);

/// <summary>
/// Step-2 company profile of multi-step registration. Address and Website are the only
/// optional fields; everything else is required (validated at the API layer).
/// </summary>
public sealed record CompanyRegistrationRequest(
    string Name,
    string CompanyType,
    string CompanySize,
    string Industry,
    string Country,
    string City,
    string? Address,
    string? Website);

/// <summary>
/// Full multi-step registration payload: personal details (step 1) + company profile
/// (step 2). Creates account, company and the CompanyId link in ONE transaction —
/// unlike <see cref="RegisterRequest"/>, whose optional CompanyId links to an
/// existing company and remains supported unchanged.
/// <para>
/// <see cref="ConfirmPassword"/> is write-only: compared exactly with
/// <see cref="Password"/> (never trimmed — whitespace is part of the password),
/// never persisted, returned or logged. <see cref="LinkedIn"/> is optional and is
/// stored on the Domain user as a canonical HTTPS personal profile URL.
/// </para>
/// </summary>
public sealed record RegisterWithCompanyRequest(
    string FullName,
    string Email,
    string Password,
    string ConfirmPassword,
    string? PhoneNumber,
    string Role,
    string? LinkedIn,
    CompanyRegistrationRequest Company);

public sealed record LoginRequest(string Email, string Password);

/// <summary>
/// Google Sign-In ID token exchange request. The ONLY accepted field is the raw Google ID token;
/// no tenant, organization, role, company, membership or platform-admin data can be supplied.
/// Redacted in <see cref="object.ToString"/> so raw ID tokens are never written to logs
/// (MVC formats action arguments at Trace). JSON binding is unaffected.
/// </summary>
public sealed record GoogleLoginRequest(string IdToken)
{
    public override string ToString() => "GoogleLoginRequest { IdToken = [REDACTED] }";
}

/// <summary>Single-use email-verification token from the delivered email link (VULN-004).</summary>
public sealed record VerifyEmailRequest(string Token);

/// <summary>
/// PR2 OTP verification body: the account email plus the exact 6-digit code delivered by the
/// verification email. The code is never trimmed or transformed before hashing.
/// <para>
/// MVC logs action arguments at Trace through <see cref="object.ToString"/>, so both fields are
/// redacted here: the raw code and the account email must never reach a log record. JSON
/// serialization, model binding, validation and the positional record contract are unaffected.
/// </para>
/// </summary>
public sealed record VerifyEmailOtpRequest(string Email, string Code)
{
    public override string ToString() =>
        "VerifyEmailOtpRequest { Email = [redacted], Code = [redacted] }";
}

/// <summary>
/// PR2 resend body. The response is identical for unknown, already-verified and pending
/// accounts, so the request itself must not grow fields that could signal account state.
/// </summary>
public sealed record ResendVerificationRequest(string Email);

/// <summary>Verification outcome message; deliberately carries no account data or tokens.</summary>
public sealed record VerifyEmailResponse(string Message);

/// <summary>Neutral resend outcome; byte-identical for every account state.</summary>
public sealed record ResendVerificationResponse(string Message);

/// <summary>
/// PR3 forgot-password body. The response is neutral for every account state, and the email is
/// redacted from <see cref="object.ToString"/> because MVC formats action arguments at Trace.
/// JSON naming/model binding/equality are unchanged.
/// </summary>
public sealed record ForgotPasswordRequest(string Email)
{
    public override string ToString() => "ForgotPasswordRequest { Email = [redacted] }";
}

/// <summary>
/// PR3 reset body. <see cref="Token"/>, <see cref="NewPassword"/> and
/// <see cref="ConfirmPassword"/> are write-only secrets: they are never trimmed or transformed,
/// never persisted in plaintext, never returned, and redacted from the MVC Trace action-argument
/// representation. The wire contract keeps the positional record names and equality semantics.
/// </summary>
public sealed record ResetPasswordRequest(string Token, string NewPassword, string ConfirmPassword)
{
    public override string ToString() =>
        "ResetPasswordRequest { Token = [redacted], NewPassword = [redacted], ConfirmPassword = [redacted] }";
}

/// <summary>Neutral forgot-password outcome; byte-identical for every account state.</summary>
public sealed record ForgotPasswordResponse(string Message);

/// <summary>Reset outcome; deliberately carries no account data, access token or refresh token.</summary>
public sealed record ResetPasswordResponse(string Message);

public sealed record RefreshRequest(string RefreshToken);

public sealed record AuthResponse(
    string AccessToken,
    string RefreshToken,
    DateTimeOffset ExpiresAtUtc,
    Guid UserId,
    string Email,
    CompanySummary? Company = null);

public sealed record CurrentUserResponse(
    Guid UserId,
    string Email,
    string? DisplayName,
    CompanySummary? Company = null,
    string? Role = null,
    string? PhoneNumber = null,
    string? LinkedIn = null);

/// <summary>
/// Authenticated password change body.
/// </summary>
public sealed record ChangePasswordRequest(
    string CurrentPassword,
    string NewPassword,
    string ConfirmPassword)
{
    public override string ToString() =>
        "ChangePasswordRequest { CurrentPassword = [redacted], NewPassword = [redacted], ConfirmPassword = [redacted] }";
}

public sealed record ChangePasswordResponse(string Message);

public sealed record UserSessionResponse(
    Guid Id,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    bool IsCurrent);

public sealed record SessionActionResponse(string Message);
