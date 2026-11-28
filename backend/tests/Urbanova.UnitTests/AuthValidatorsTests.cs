using FluentAssertions;
using Urbanova.Application.Auth;

namespace Urbanova.UnitTests;

/// <summary>Phase 3: first validation level (API input). Business + DB rules arrive in later phases.</summary>
public sealed class AuthValidatorsTests
{
    [Fact]
    public void Register_Valid_Passes()
    {
        var r = new RegisterRequestValidator().Validate(new RegisterRequest("user@example.com", "Str0ng!Pass1", "Ada"));
        r.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("not-an-email", "Str0ng!Pass1")]
    [InlineData("user@example.com", "short")]
    [InlineData("", "Str0ng!Pass1")]
    [InlineData("user@example.com", "")]
    public void Register_Invalid_Fails(string email, string password)
    {
        var r = new RegisterRequestValidator().Validate(new RegisterRequest(email, password, null));
        r.IsValid.Should().BeFalse();
    }

    [Fact]
    public void Login_Valid_Passes()
    {
        new LoginRequestValidator().Validate(new LoginRequest("user@example.com", "whatever1!")).IsValid.Should().BeTrue();
    }

    [Fact]
    public void Login_BlankPassword_Fails()
    {
        new LoginRequestValidator().Validate(new LoginRequest("user@example.com", "")).IsValid.Should().BeFalse();
    }

    // ---- Google Sign-In validator ----

    [Fact]
    public void GoogleLogin_ValidJwtShape_Passes()
    {
        new GoogleLoginRequestValidator()
            .Validate(new GoogleLoginRequest("header.payload.signature"))
            .IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-jwt")]
    [InlineData("two.parts")]
    [InlineData("too.many.jwt.parts")]
    [InlineData("a.b.")]
    [InlineData("a..c")]
    [InlineData(".b.c")]
    public void GoogleLogin_InvalidTokenShape_FailsWithoutEchoingToken(string idToken)
    {
        var result = new GoogleLoginRequestValidator().Validate(new GoogleLoginRequest(idToken));
        result.IsValid.Should().BeFalse();
        if (!string.IsNullOrEmpty(idToken))
            result.Errors.Select(e => e.ErrorMessage).Should().NotContain(m => m.Contains(idToken, StringComparison.Ordinal));
    }

    [Fact]
    public void GoogleLogin_OverlongToken_Fails()
    {
        var overlong = $"{new string('a', 4000)}.{new string('b', 4000)}.{new string('c', 300)}";
        new GoogleLoginRequestValidator().Validate(new GoogleLoginRequest(overlong)).IsValid.Should().BeFalse();
    }

    [Fact]
    public void GoogleLoginRequest_ToString_RedactsIdToken_AndJsonUnchanged()
    {
        var secretToken = "eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiIxMjMifQ.c2lnbmF0dXJl";
        var req = new GoogleLoginRequest(secretToken);
        req.ToString().Should().NotContain(secretToken);
        req.IdToken.Should().Be(secretToken);
        System.Text.Json.JsonSerializer.Serialize(req, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))
            .Should().Be("{\"idToken\":\"" + secretToken + "\"}");
    }

    [Fact]
    public void GoogleLogin_ExtraUnknownFields_NotAccepted_OnlyIdToken()
    {
        // GoogleLoginRequest exposes ONLY IdToken — no tenant/org/role/admin field exists.
        typeof(GoogleLoginRequest).GetProperties().Select(p => p.Name).Should().BeEquivalentTo("IdToken");
    }

    [Fact]
    public void Refresh_Empty_Fails()
    {
        new RefreshRequestValidator().Validate(new RefreshRequest("")).IsValid.Should().BeFalse();
    }

    [Fact]
    public void VerifyEmail_ValidToken_Passes() =>
        new VerifyEmailRequestValidator()
            .Validate(new VerifyEmailRequest("abc123-_XYZ"))
            .IsValid.Should().BeTrue();

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void VerifyEmail_EmptyToken_Fails(string? token) =>
        new VerifyEmailRequestValidator()
            .Validate(new VerifyEmailRequest(token!))
            .IsValid.Should().BeFalse();

    [Fact]
    public void VerifyEmail_OverlongToken_Fails() =>
        new VerifyEmailRequestValidator()
            .Validate(new VerifyEmailRequest(new string('a', 513)))
            .IsValid.Should().BeFalse();

    // --- PR2 email OTP + resend validation ---

    [Fact]
    public void VerifyEmailOtp_Valid_Passes() =>
        new VerifyEmailOtpRequestValidator()
            .Validate(new VerifyEmailOtpRequest("user@example.com", "012345"))
            .IsValid.Should().BeTrue();

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12345a")]
    [InlineData("12345 ")]
    [InlineData("\u0661\u0662\u0663\u0664\u0665\u0666")]
    public void VerifyEmailOtp_InvalidCode_Fails(string? code)
    {
        var result = new VerifyEmailOtpRequestValidator()
            .Validate(new VerifyEmailOtpRequest("user@example.com", code!));

        result.IsValid.Should().BeFalse();
        if (!string.IsNullOrEmpty(code))
            result.Errors.Select(error => error.ErrorMessage)
                .Should().NotContain(message => message.Contains(code, StringComparison.Ordinal),
                    "validation messages must never echo the submitted code");
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-email")]
    public void VerifyEmailOtp_InvalidEmail_Fails(string email) =>
        new VerifyEmailOtpRequestValidator()
            .Validate(new VerifyEmailOtpRequest(email, "123456"))
            .IsValid.Should().BeFalse();

    [Fact]
    public void VerifyEmailOtp_OverlongEmail_Fails() =>
        new VerifyEmailOtpRequestValidator()
            .Validate(new VerifyEmailOtpRequest(new string('a', 250) + "@example.com", "123456"))
            .IsValid.Should().BeFalse();

    [Fact]
    public void ResendVerification_Valid_Passes() =>
        new ResendVerificationRequestValidator()
            .Validate(new ResendVerificationRequest("user@example.com"))
            .IsValid.Should().BeTrue();

    [Theory]
    [InlineData("")]
    [InlineData("not-an-email")]
    public void ResendVerification_InvalidEmail_Fails(string email) =>
        new ResendVerificationRequestValidator()
            .Validate(new ResendVerificationRequest(email))
            .IsValid.Should().BeFalse();

    // --- Multi-step registration: personal (step 1) + company (step 2) ---

    private static RegisterWithCompanyRequest ValidRegistration(
        string fullName = "Ada Lovelace",
        string email = "ada@example.com",
        string password = "Str0ng!Pass1",
        string? confirmPassword = null,
        string? phoneNumber = "+1 555 010 2030",
        string role = "Site Engineer",
        string? linkedIn = null,
        string companyType = "Engineering Firm",
        string companySize = "11-50",
        string industry = "Construction",
        string country = "United Kingdom",
        string city = "London",
        string? address = null,
        string? website = null) => new(
            fullName, email, password, confirmPassword ?? password, phoneNumber, role, linkedIn,
            new CompanyRegistrationRequest(
                "Analytical Engines", companyType, companySize, industry, country, city, address, website));

    [Fact]
    public void RegisterWithCompany_Valid_Passes() =>
        new RegisterWithCompanyRequestValidator().Validate(ValidRegistration()).IsValid.Should().BeTrue();

    [Fact]
    public void RegisterWithCompany_OptionalsOmitted_Passes() =>
        new RegisterWithCompanyRequestValidator()
            .Validate(ValidRegistration(phoneNumber: null))
            .IsValid.Should().BeTrue();

    [Fact]
    public void RegisterWithCompany_RoleCaseInsensitive_Passes() =>
        new RegisterWithCompanyRequestValidator()
            .Validate(ValidRegistration(role: "engineer"))
            .IsValid.Should().BeTrue();

    [Fact]
    public void RegisterWithCompany_MissingCompany_Fails()
    {
        var r = new RegisterWithCompanyRequest(
            "Ada", "ada@example.com", "Str0ng!Pass1", "Str0ng!Pass1", null, "Engineer", null, null!);
        var result = new RegisterWithCompanyRequestValidator().Validate(r);
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.ErrorMessage.Contains("Company information is required"));
    }

    [Theory]
    [InlineData("", "Str0ng!Pass1")]
    [InlineData("Ada", "short")]
    [InlineData("Ada", "")]
    public void RegisterWithCompany_MissingOrWeakPersonalFields_Fail(string fullName, string password) =>
        new RegisterWithCompanyRequestValidator()
            .Validate(ValidRegistration(fullName: fullName, password: password))
            .IsValid.Should().BeFalse();

    [Theory]
    [InlineData("Astronaut")]
    [InlineData("")]
    public void RegisterWithCompany_InvalidRole_Fails(string role) =>
        new RegisterWithCompanyRequestValidator()
            .Validate(ValidRegistration(role: role))
            .IsValid.Should().BeFalse();

    [Theory]
    [InlineData("Bakery", "11-50", "Urban Planning")]
    [InlineData("Consulting Office", "500+", "Urban Planning")]
    [InlineData("Consulting Office", "11-50", "Space")]
    public void RegisterWithCompany_InvalidCompanyValues_Fail(string type, string size, string industry) =>
        new RegisterWithCompanyRequestValidator()
            .Validate(ValidRegistration(companyType: type, companySize: size, industry: industry))
            .IsValid.Should().BeFalse();

    [Fact]
    public void RegisterWithCompany_MissingLocation_Fails()
    {
        var validator = new RegisterWithCompanyRequestValidator();
        validator.Validate(ValidRegistration(country: "")).IsValid.Should().BeFalse();
        validator.Validate(ValidRegistration(city: "")).IsValid.Should().BeFalse();
    }

    [Fact]
    public void RegisterWithCompany_PhoneTooLong_Fails() =>
        new RegisterWithCompanyRequestValidator()
            .Validate(ValidRegistration(phoneNumber: new string('5', 31)))
            .IsValid.Should().BeFalse();

    [Theory]
    [InlineData("notaurl")]
    [InlineData("example.com")]
    [InlineData("ftp://example.com")]
    [InlineData("http://")]
    public void RegisterWithCompany_InvalidWebsite_Fails(string website) =>
        new RegisterWithCompanyRequestValidator()
            .Validate(ValidRegistration(website: website))
            .IsValid.Should().BeFalse();

    [Theory]
    [InlineData("https://example.com")]
    [InlineData("http://example.com/path?q=1")]
    public void RegisterWithCompany_ValidWebsite_Passes(string website) =>
        new RegisterWithCompanyRequestValidator()
            .Validate(ValidRegistration(website: website))
            .IsValid.Should().BeTrue();

    // --- Confirm password (write-only, exact comparison) ---

    [Fact]
    public void RegisterWithCompany_ConfirmPasswordMissing_Fails()
    {
        var request = ValidRegistration() with { ConfirmPassword = null! };
        var result = new RegisterWithCompanyRequestValidator().Validate(request);
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "ConfirmPassword");
    }

    [Fact]
    public void RegisterWithCompany_ConfirmPasswordEmpty_Fails() =>
        new RegisterWithCompanyRequestValidator()
            .Validate(ValidRegistration(confirmPassword: ""))
            .IsValid.Should().BeFalse();

    [Fact]
    public void RegisterWithCompany_ConfirmPasswordMismatch_Fails()
    {
        var result = new RegisterWithCompanyRequestValidator()
            .Validate(ValidRegistration(confirmPassword: "Str0ng!Pass2"));
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.PropertyName == "ConfirmPassword"
            && e.ErrorMessage == "Password confirmation does not match.");
    }

    [Fact]
    public void RegisterWithCompany_ConfirmPasswordExactMatch_Passes() =>
        new RegisterWithCompanyRequestValidator()
            .Validate(ValidRegistration(confirmPassword: "Str0ng!Pass1"))
            .IsValid.Should().BeTrue();

    [Fact]
    public void RegisterWithCompany_ConfirmPasswordIsNotTrimmed()
    {
        var validator = new RegisterWithCompanyRequestValidator();

        // Confirmation must equal the password character-for-character: a trimmed value
        // never matches a password with surrounding whitespace.
        validator.Validate(ValidRegistration(password: " Str0ng!Pass1 ", confirmPassword: "Str0ng!Pass1"))
            .IsValid.Should().BeFalse();
        validator.Validate(ValidRegistration(password: " Str0ng!Pass1 ", confirmPassword: " Str0ng!Pass1 "))
            .IsValid.Should().BeTrue("whitespace is part of the password on both sides");
    }

    // --- LinkedIn profile URL (optional) ---

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("https://www.linkedin.com/in/ana-silva")]
    [InlineData("https://linkedin.com/in/ana-silva")]
    [InlineData("https://eg.linkedin.com/in/ana-silva")]
    [InlineData("https://WWW.LINKEDIN.COM/in/Ana-Silva/")]
    public void RegisterWithCompany_LinkedInValidOrAbsent_Passes(string? linkedIn) =>
        new RegisterWithCompanyRequestValidator()
            .Validate(ValidRegistration(linkedIn: linkedIn))
            .IsValid.Should().BeTrue();

    [Theory]
    [InlineData("http://www.linkedin.com/in/ana-silva")]
    [InlineData("https://example.com/in/ana-silva")]
    [InlineData("https://linkedin.com.evil.example/in/ana-silva")]
    [InlineData("https://www.linkedin.com/company/urbanova")]
    [InlineData("https://www.linkedin.com/in/")]
    [InlineData("https://www.linkedin.com/in/ana-silva#about")]
    [InlineData("https://www.linkedin.com/in/ana-silva#")]
    [InlineData("https://www.linkedin.com/in/ana-silva?trk=profile")]
    [InlineData("https://www.linkedin.com/in/ana-silva?")]
    [InlineData("https://user:pass@www.linkedin.com/in/ana-silva")]
    [InlineData("https://@www.linkedin.com/in/ana-silva")]
    [InlineData("https://www.linkedin.com:8443/in/ana-silva")]
    [InlineData("https://www.linkedin.com/in/ana-silva//")]
    [InlineData("https://www.linkedin.com/in/ana%2Fsilva")]
    [InlineData("https://www.linkedin.com/in/%2e%2e")]
    [InlineData("ana-silva")]
    public void RegisterWithCompany_InvalidLinkedIn_Fails(string linkedIn)
    {
        var result = new RegisterWithCompanyRequestValidator()
            .Validate(ValidRegistration(linkedIn: linkedIn));
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.PropertyName == "LinkedIn"
            && e.ErrorMessage == "LinkedIn must be a valid HTTPS personal profile URL.");
    }

    [Fact]
    public void RegisterWithCompany_OverlongLinkedIn_Fails() =>
        new RegisterWithCompanyRequestValidator()
            .Validate(ValidRegistration(
                linkedIn: "https://www.linkedin.com/in/" + new string('a', LinkedInProfileUrl.MaxLength)))
            .IsValid.Should().BeFalse();

    // --- Role values (offered Product list + legacy acceptance) ---

    [Theory]
    [InlineData("Architect")]
    [InlineData("Site Engineer")]
    [InlineData("Project Manager")]
    [InlineData("Sustainability Specialist")]
    [InlineData("Consultant")]
    [InlineData("Developer")]
    [InlineData("Other")]
    [InlineData("site engineer")]
    [InlineData("  Project Manager  ")]
    public void RegisterWithCompany_OfferedRoles_Pass(string role) =>
        new RegisterWithCompanyRequestValidator()
            .Validate(ValidRegistration(role: role))
            .IsValid.Should().BeTrue();

    [Fact]
    public void RegisterWithCompany_LegacyRoleEngineer_StillPasses() =>
        new RegisterWithCompanyRequestValidator()
            .Validate(ValidRegistration(role: "Engineer"))
            .IsValid.Should().BeTrue("legacy Engineer stays accepted for backward compatibility");

    [Fact]
    public void RegisterWithCompany_UnknownRole_FailsWithSafeMessage()
    {
        var result = new RegisterWithCompanyRequestValidator()
            .Validate(ValidRegistration(role: "Astronaut"));
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.PropertyName == "Role" && e.ErrorMessage == "The selected role is not supported.");
    }

    // --- Company type values (offered Product list) ---

    [Theory]
    [InlineData("Consulting Office")]
    [InlineData("Engineering Firm")]
    [InlineData("Architecture Firm")]
    [InlineData("Real Estate Developer")]
    [InlineData("Urban Planning Firm")]
    [InlineData("Sustainability Consulting")]
    [InlineData("Other")]
    [InlineData("engineering firm")]
    [InlineData("  Real Estate Developer  ")]
    public void RegisterWithCompany_OfferedCompanyTypes_Pass(string companyType) =>
        new RegisterWithCompanyRequestValidator()
            .Validate(ValidRegistration(companyType: companyType))
            .IsValid.Should().BeTrue();

    [Fact]
    public void RegisterWithCompany_UnknownCompanyType_FailsWithSafeMessage()
    {
        var result = new RegisterWithCompanyRequestValidator()
            .Validate(ValidRegistration(companyType: "Bakery"));
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.PropertyName == "Company.CompanyType"
            && e.ErrorMessage == "The selected company type is not supported.");
    }

    // --- Industry values (offered Product list + legacy acceptance) ---

    [Theory]
    [InlineData("Construction")]
    [InlineData("Real Estate")]
    [InlineData("Urban Planning")]
    [InlineData("Environmental Services")]
    [InlineData("Architecture")]
    [InlineData("Other")]
    [InlineData("construction")]
    [InlineData("  Environmental Services  ")]
    public void RegisterWithCompany_OfferedIndustries_Pass(string industry) =>
        new RegisterWithCompanyRequestValidator()
            .Validate(ValidRegistration(industry: industry))
            .IsValid.Should().BeTrue();

    [Fact]
    public void RegisterWithCompany_LegacyIndustry_StillPasses() =>
        new RegisterWithCompanyRequestValidator()
            .Validate(ValidRegistration(industry: "Architecture & Engineering"))
            .IsValid.Should().BeTrue("legacy Architecture & Engineering stays accepted for backward compatibility");

    [Fact]
    public void RegisterWithCompany_UnknownIndustry_FailsWithSafeMessage()
    {
        var result = new RegisterWithCompanyRequestValidator()
            .Validate(ValidRegistration(industry: "Space"));
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.PropertyName == "Company.Industry"
            && e.ErrorMessage == "The selected industry is not supported.");
    }

    // --- PR3 password recovery ---

    [Fact]
    public void ForgotPassword_ValidEmail_Passes() =>
        new ForgotPasswordRequestValidator()
            .Validate(new ForgotPasswordRequest("user@example.com"))
            .IsValid.Should().BeTrue();

    [Theory]
    [InlineData("")]
    [InlineData("not-an-email")]
    public void ForgotPassword_InvalidEmail_Fails(string email) =>
        new ForgotPasswordRequestValidator()
            .Validate(new ForgotPasswordRequest(email))
            .IsValid.Should().BeFalse();

    [Fact]
    public void ResetPassword_ValidRequest_Passes() =>
        new ResetPasswordRequestValidator()
            .Validate(new ResetPasswordRequest("opaque-reset-token", "Str0ng!Pass1", "Str0ng!Pass1"))
            .IsValid.Should().BeTrue();

    [Theory]
    [InlineData("", "Str0ng!Pass1", "Str0ng!Pass1")]
    [InlineData("token", "", "")]
    [InlineData("token", "short", "short")]
    [InlineData("token", "Str0ng!Pass1", "Str0ng!Pass2")]
    public void ResetPassword_InvalidShape_Fails(string token, string password, string confirm) =>
        new ResetPasswordRequestValidator()
            .Validate(new ResetPasswordRequest(token, password, confirm))
            .IsValid.Should().BeFalse();

    [Fact]
    public void ResetPassword_PasswordWhitespaceIsNotTrimmed() =>
        new ResetPasswordRequestValidator()
            .Validate(new ResetPasswordRequest("token", " Str0ng!Pass1 ", "Str0ng!Pass1"))
            .IsValid.Should().BeFalse("confirmation is compared exactly, without trimming");
    [Theory]
    [InlineData("", "Str0ng!Pass1", "Str0ng!Pass1")]
    [InlineData("CurrentPass1!", "", "")]
    [InlineData("CurrentPass1!", "short", "short")]
    [InlineData("CurrentPass1!", "Str0ng!Pass1", "Str0ng!Pass2")]
    [InlineData("SamePass!123", "SamePass!123", "SamePass!123")]
    public void ChangePassword_InvalidShape_Fails(string current, string next, string confirm) =>
        new ChangePasswordRequestValidator()
            .Validate(new ChangePasswordRequest(current, next, confirm))
            .IsValid.Should().BeFalse();

    [Fact]
    public void ChangePassword_ValidShape_Succeeds() =>
        new ChangePasswordRequestValidator()
            .Validate(new ChangePasswordRequest("OldPass!123", "NewStr0ng!Pass1", "NewStr0ng!Pass1"))
            .IsValid.Should().BeTrue();
}
