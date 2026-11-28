using FluentValidation;
using Urbanova.Application.Companies;

namespace Urbanova.Application.Auth;

/// <summary>API-level input validation (first of the multi-level validation chain).</summary>
public sealed class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public RegisterRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.Password).NotEmpty().MinimumLength(8).MaximumLength(100);
        RuleFor(x => x.DisplayName).MaximumLength(200).When(x => x.DisplayName is not null);
    }
}

public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.Password).NotEmpty().MaximumLength(100);
    }
}

/// <summary>
/// Google Sign-In ID token body: required, bounded and shaped like a compact JWS (three
/// non-empty base64url segments). Shape checks never echo the submitted token; cryptographic
/// validation happens in <see cref="IGoogleTokenVerifier"/>. No additional field is accepted.
/// </summary>
public sealed class GoogleLoginRequestValidator : AbstractValidator<GoogleLoginRequest>
{
    private const int IdTokenMaxLength = 8192;

    public GoogleLoginRequestValidator()
    {
        RuleFor(x => x.IdToken)
            .NotEmpty().WithMessage("Google ID token is required.")
            .MaximumLength(IdTokenMaxLength).WithMessage("Google ID token exceeds maximum length.")
            .Must(LooksLikeJwt).WithMessage("Google ID token format is invalid.");
    }

    private static bool LooksLikeJwt(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return false;
        var parts = token.Trim().Split('.');
        if (parts.Length != 3) return false;
        return parts.All(p => p.Length > 0 && p.All(IsBase64UrlChar));
    }

    private static bool IsBase64UrlChar(char c) =>
        c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_' or '=';
}

public sealed class RefreshRequestValidator : AbstractValidator<RefreshRequest>
{
    public RefreshRequestValidator()
    {
        RuleFor(x => x.RefreshToken).NotEmpty().MaximumLength(512);
    }
}

/// <summary>
/// Email-verification token body: required and bounded. The token's actual validity is
/// decided by the hash lookup — never by request-shape rules that could mirror token state.
/// </summary>
public sealed class VerifyEmailRequestValidator : AbstractValidator<VerifyEmailRequest>
{
    public VerifyEmailRequestValidator()
    {
        RuleFor(x => x.Token).NotEmpty().MaximumLength(512);
    }
}

/// <summary>
/// PR2 OTP body: email shape plus an exact 6 ASCII-digit code. The code is neither trimmed
/// nor transformed — the submitted value is hashed as-is. Wrong/expired/max-attempt state is
/// decided by the service so request-shape errors cannot mirror challenge state, and the
/// messages never echo the submitted code.
/// </summary>
public sealed class VerifyEmailOtpRequestValidator : AbstractValidator<VerifyEmailOtpRequest>
{
    public VerifyEmailOtpRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.Code)
            .NotEmpty().WithMessage("Verification code is required.")
            .Must(IsSixAsciiDigits).WithMessage("Verification code must be exactly 6 digits.");
    }

    private static bool IsSixAsciiDigits(string? code) =>
        code is { Length: 6 } && code.All(c => c is >= '0' and <= '9');
}

/// <summary>PR2 resend body: email only; account state is never part of the request shape.</summary>
public sealed class ResendVerificationRequestValidator : AbstractValidator<ResendVerificationRequest>
{
    public ResendVerificationRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
    }
}

/// <summary>
/// Step-2 company profile validation for multi-step registration. All fields required
/// except Address and Website; allowed values come from <see cref="CompanyAttributeValues"/>
/// (matched case-insensitively, stored canonically).
/// </summary>
public sealed class CompanyRegistrationRequestValidator : AbstractValidator<CompanyRegistrationRequest>
{
    public CompanyRegistrationRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);

        RuleFor(x => x.CompanyType).NotEmpty().MaximumLength(CompanyAttributeValues.CompanyTypeMaxLength);
        RuleFor(x => x.CompanyType)
            .Must(v => CompanyAttributeValues.CanonicalCompanyType(v) is not null)
            .WithMessage("The selected company type is not supported.")
            .When(x => !string.IsNullOrWhiteSpace(x.CompanyType));

        RuleFor(x => x.CompanySize).NotEmpty().MaximumLength(CompanyAttributeValues.CompanySizeMaxLength);
        RuleFor(x => x.CompanySize)
            .Must(v => CompanyAttributeValues.CanonicalCompanySize(v) is not null)
            .WithMessage($"Company size must be one of: {string.Join(", ", CompanyAttributeValues.CompanySizes)}.")
            .When(x => !string.IsNullOrWhiteSpace(x.CompanySize));

        RuleFor(x => x.Industry).NotEmpty().MaximumLength(CompanyAttributeValues.IndustryMaxLength);
        RuleFor(x => x.Industry)
            .Must(v => CompanyAttributeValues.CanonicalIndustry(v) is not null)
            .WithMessage("The selected industry is not supported.")
            .When(x => !string.IsNullOrWhiteSpace(x.Industry));

        RuleFor(x => x.Country).NotEmpty().MaximumLength(CompanyAttributeValues.CountryMaxLength);
        RuleFor(x => x.City).NotEmpty().MaximumLength(CompanyAttributeValues.CityMaxLength);
        RuleFor(x => x.Address).MaximumLength(CompanyAttributeValues.AddressMaxLength).When(x => x.Address is not null);
        RuleFor(x => x.Website).MaximumLength(CompanyAttributeValues.WebsiteMaxLength).When(x => x.Website is not null);
        RuleFor(x => x.Website)
            .Must(CompanyAttributeValues.IsValidWebsite)
            .WithMessage("Website must be a valid absolute http(s) URL.")
            .When(x => !string.IsNullOrWhiteSpace(x.Website));
    }
}

/// <summary>
/// PR3 forgot-password body: a normalized Identity email lookup happens only after this shape
/// check. The response never reflects whether the address exists.
/// </summary>
public sealed class ForgotPasswordRequestValidator : AbstractValidator<ForgotPasswordRequest>
{
    public ForgotPasswordRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
    }
}

/// <summary>
/// PR3 reset body: a required opaque token with a safe upper bound (a 32-byte Base64Url token
/// is 43 characters) and the password fields exactly as approved. Passwords are never trimmed
/// or transformed; the confirmation must match exactly. The configured Identity password policy
/// is checked by the service before any token lookup.
/// </summary>
public sealed class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequest>
{
    private const int ResetTokenMaxLength = 64;

    public ResetPasswordRequestValidator()
    {
        RuleFor(x => x.Token).NotEmpty().MaximumLength(ResetTokenMaxLength);
        RuleFor(x => x.NewPassword).NotEmpty().MinimumLength(8).MaximumLength(100);
        RuleFor(x => x.ConfirmPassword)
            .NotEmpty().WithMessage("Password confirmation is required.")
            .MaximumLength(100)
            .Equal(x => x.NewPassword).WithMessage("Password confirmation does not match.");
    }
}

/// <summary>Multi-step registration payload validation (personal details + company profile).</summary>
public sealed class RegisterWithCompanyRequestValidator : AbstractValidator<RegisterWithCompanyRequest>
{
    /// <summary>Loose cap — phone formats vary; presence is optional ("for now").</summary>
    private const int PhoneNumberMaxLength = 30;

    public RegisterWithCompanyRequestValidator()
    {
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.Password).NotEmpty().MinimumLength(8).MaximumLength(100);

        // Write-only confirmation: compared exactly (no trimming — whitespace is part of the
        // password), never persisted, returned or logged. Runs before any DB work.
        RuleFor(x => x.ConfirmPassword)
            .NotEmpty().WithMessage("Password confirmation is required.")
            .MaximumLength(100)
            .Equal(x => x.Password).WithMessage("Password confirmation does not match.");

        RuleFor(x => x.PhoneNumber).MaximumLength(PhoneNumberMaxLength).When(x => x.PhoneNumber is not null);

        // Optional; absent/blank means "no LinkedIn profile". Present values must be HTTPS
        // LinkedIn personal profile URLs (shape-checked only — ownership is never verified).
        RuleFor(x => x.LinkedIn)
            .Must(v => LinkedInProfileUrl.Normalize(v) is not null)
            .WithMessage("LinkedIn must be a valid HTTPS personal profile URL.")
            .When(x => !string.IsNullOrWhiteSpace(x.LinkedIn));

        RuleFor(x => x.Role).NotEmpty().MaximumLength(UserRoleValues.MaxLength);
        RuleFor(x => x.Role)
            .Must(v => UserRoleValues.IsValid(v))
            .WithMessage("The selected role is not supported.")
            .When(x => !string.IsNullOrWhiteSpace(x.Role));

        RuleFor(x => x.Company).NotNull().WithMessage("Company information is required.");
        RuleFor(x => x.Company)
            .SetValidator(new CompanyRegistrationRequestValidator()!)
            .When(x => x.Company is not null);
    }
}

/// <summary>
/// Authenticated change-password validation: current password, new password meeting basic bounds,
/// and exact confirmation match. Identity password policies and current password verification
/// are executed in the service.
/// </summary>
public sealed class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordRequestValidator()
    {
        RuleFor(x => x.CurrentPassword)
            .NotEmpty().WithMessage("Current password is required.")
            .MaximumLength(100);

        RuleFor(x => x.NewPassword)
            .NotEmpty().WithMessage("New password is required.")
            .MinimumLength(8).MaximumLength(100);

        RuleFor(x => x.ConfirmPassword)
            .NotEmpty().WithMessage("Password confirmation is required.")
            .MaximumLength(100)
            .Equal(x => x.NewPassword).WithMessage("Password confirmation does not match.");

        RuleFor(x => x.NewPassword)
            .NotEqual(x => x.CurrentPassword)
            .WithMessage("New password must be different from current password.")
            .When(x => !string.IsNullOrEmpty(x.CurrentPassword) && !string.IsNullOrEmpty(x.NewPassword));
    }
}
