using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Urbanova.IntegrationTests;

/// <summary>Phase 14: OpenAPI annotations generate a valid document (no broken schemas).</summary>
public sealed class ApiDocsTests : IClassFixture<TestAppFixture>
{
    private readonly WebApplicationFactory<Program> _factory;

    public ApiDocsTests(TestAppFixture fixture)
    {
        // Guarded shared test host (TestApp pins the Development environment for swagger).
        _factory = fixture.Factory;
    }

    [Fact]
    public async Task OpenApiDocument_IsReachable()
    {
        using var client = _factory.CreateClient();
        var res = await client.GetAsync("/swagger/v1/swagger.json");
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await res.Content.ReadAsStringAsync();
        body.Should().Contain("/api/projects").And.Contain("/api/auth/register")
            .And.Contain("/api/auth/register-with-company")
            .And.Contain("/api/auth/verify-email")
            .And.Contain("/api/auth/verify-email/otp")
            .And.Contain("/api/auth/resend-verification")
            .And.Contain("/api/auth/forgot-password")
            .And.Contain("/api/auth/reset-password");

        // Multi-step registration example shows the personal + company payload (not a placeholder GUID).
        body.Should().Contain("Greenline Urban Consulting").And.Contain("fullName");

        // VULN-001: the operation documents the token-less neutral 202 only — never the
        // old token-returning 201 (email enumeration via differential responses).
        using var doc = JsonDocument.Parse(body);
        var responses = doc.RootElement
            .GetProperty("paths")
            .GetProperty("/api/auth/register-with-company")
            .GetProperty("post")
            .GetProperty("responses");
        responses.TryGetProperty("202", out _).Should().BeTrue(
            "the neutral accepted response is the documented success");
        responses.TryGetProperty("201", out _).Should().BeFalse(
            "register-with-company must not advertise a token-returning 201");

        // VULN-004: verify-email documents its 200/400 contract only (one generic failure —
        // the OpenAPI surface carries no token-state detail).
        var verifyResponses = doc.RootElement
            .GetProperty("paths")
            .GetProperty("/api/auth/verify-email")
            .GetProperty("post")
            .GetProperty("responses");
        verifyResponses.TryGetProperty("200", out _).Should().BeTrue();
        verifyResponses.TryGetProperty("400", out _).Should().BeTrue();
    }

    /// <summary>
    /// PR #1: the registration contract is documented exactly — required vs optional fields,
    /// offered Product enums (legacy values absent), the additive /me linkedIn, the approved
    /// OTP mail routes, and no plan/subscription field.
    /// </summary>
    [Fact]
    public async Task OpenApiDocument_DocumentsRegistrationProfileOfferings()
    {
        using var client = _factory.CreateClient();
        var res = await client.GetAsync("/swagger/v1/swagger.json");
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());

        var schemas = doc.RootElement.GetProperty("components").GetProperty("schemas");
        var request = schemas.GetProperty("RegisterWithCompanyRequest");

        var required = request.GetProperty("required").EnumerateArray()
            .Select(element => element.GetString()!).ToArray();
        required.Should().BeEquivalentTo(
            "fullName", "email", "password", "confirmPassword", "role", "company");
        required.Should().NotContain("linkedIn", "linkedIn is optional");
        required.Should().NotContain("phoneNumber", "phoneNumber is optional");

        var properties = request.GetProperty("properties");
        var confirmPassword = properties.GetProperty("confirmPassword");
        confirmPassword.GetProperty("type").GetString().Should().Be("string");
        confirmPassword.GetProperty("writeOnly").GetBoolean().Should().BeTrue(
            "confirmPassword is a write-only request field");
        AssertNotNullable(confirmPassword, "confirmPassword");
        confirmPassword.GetProperty("description").GetString()
            .Should().Contain("Write-only");
        properties.GetProperty("linkedIn").GetProperty("description").GetString()
            .Should().Contain("LinkedIn");

        foreach (var requiredString in new[] { "fullName", "email", "password", "confirmPassword", "role" })
            AssertNotNullable(properties.GetProperty(requiredString), requiredString);

        Values(properties.GetProperty("role")).Should().Equal(
            "Architect", "Site Engineer", "Project Manager", "Sustainability Specialist",
            "Consultant", "Developer", "Other");

        properties.GetProperty("company").GetProperty("$ref").GetString()
            .Should().Be("#/components/schemas/CompanyRegistrationRequest");
        var company = schemas.GetProperty("CompanyRegistrationRequest");
        string[] companyRequired = company.GetProperty("required").EnumerateArray()
            .Select(element => element.GetString()!).ToArray();
        companyRequired.Should().BeEquivalentTo(
            "name", "companyType", "companySize", "industry", "country", "city");
        companyRequired.Should().NotContain("address", "address is optional");
        companyRequired.Should().NotContain("website", "website is optional");

        var companyProperties = company.GetProperty("properties");
        foreach (var requiredString in new[]
        {
            "name", "companyType", "companySize", "industry", "country", "city",
        })
        {
            AssertNotNullable(companyProperties.GetProperty(requiredString), requiredString);
        }

        Values(companyProperties.GetProperty("companyType")).Should().Equal(
            "Consulting Office", "Engineering Firm", "Architecture Firm", "Real Estate Developer",
            "Urban Planning Firm", "Sustainability Consulting", "Other");
        Values(companyProperties.GetProperty("companySize")).Should().Equal("1-10", "11-50", "51-200", "200+");
        Values(companyProperties.GetProperty("industry")).Should().Equal(
            "Construction", "Real Estate", "Urban Planning", "Environmental Services",
            "Architecture", "Other");

        // Legacy values stay accepted by the API but are never advertised in the document.
        Values(properties.GetProperty("role")).Should().NotContain("Engineer");
        Values(companyProperties.GetProperty("industry"))
            .Should().NotContain("Architecture & Engineering");

        // The example uses only offered Product values and a non-secret placeholder credential.
        var example = request.GetProperty("example");
        example.GetProperty("confirmPassword").GetString().Should().Be("[confirm-password]");
        example.GetProperty("role").GetString().Should().Be("Site Engineer");
        example.GetProperty("linkedIn").GetString().Should().Be("https://www.linkedin.com/in/ana-silva");
        example.GetProperty("company").GetProperty("companyType").GetString().Should().Be("Engineering Firm");
        example.GetProperty("company").GetProperty("industry").GetString().Should().Be("Construction");

        // GET /me exposes the additive optional linkedIn; no plan/subscription field leaks.
        schemas.GetProperty("CurrentUserResponse").GetProperty("properties")
            .TryGetProperty("linkedIn", out _).Should().BeTrue();
        request.GetRawText().Should().NotContain("plan").And.NotContain("subscription");

        // PR3 adds the two recovery routes; the approved OTP route stays nested under
        // verify-email and the neutral resend route stays explicit. No unrelated OTP route.
        var paths = doc.RootElement.GetProperty("paths");
        paths.TryGetProperty("/api/auth/forgot-password", out _).Should().BeTrue();
        paths.TryGetProperty("/api/auth/reset-password", out _).Should().BeTrue();
        paths.TryGetProperty("/api/auth/otp", out _).Should().BeFalse(
            "the approved OTP route is POST /api/auth/verify-email/otp");
        paths.GetProperty("/api/auth/verify-email/otp").GetProperty("post")
            .GetProperty("responses").TryGetProperty("200", out _).Should().BeTrue();
        paths.GetProperty("/api/auth/resend-verification").GetProperty("post")
            .GetProperty("responses").TryGetProperty("202", out _).Should().BeTrue();
    }

    /// <summary>
    /// PR2: the OTP verification and neutral resend contracts are documented with their exact
    /// response media types, fake example.com payloads and placeholder codes only.
    /// </summary>
    [Fact]
    public async Task OpenApiDocument_DocumentsEmailOtpAndResendContracts()
    {
        using var client = _factory.CreateClient();
        var res = await client.GetAsync("/swagger/v1/swagger.json");
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());

        var paths = doc.RootElement.GetProperty("paths");
        var otp = paths.GetProperty("/api/auth/verify-email/otp").GetProperty("post");
        var otpResponses = otp.GetProperty("responses");
        foreach (var status in new[] { "200", "400", "429" })
            otpResponses.TryGetProperty(status, out _).Should().BeTrue($"OTP must document {status}");

        var otpBadRequest = otpResponses.GetProperty("400").GetProperty("content");
        otpBadRequest.TryGetProperty("application/problem+json", out var otpValidation).Should().BeTrue();
        otpValidation.GetProperty("schema").GetProperty("$ref").GetString()
            .Should().Be("#/components/schemas/AuthValidationProblemDetails");
        otpBadRequest.TryGetProperty("application/json", out var otpProblem).Should().BeTrue(
            "OTP service failures are generic service ProblemDetails");
        otpProblem.GetProperty("schema").GetProperty("$ref").GetString()
            .Should().Be("#/components/schemas/ProblemDetails");

        var otpSchemaRef = otp.GetProperty("requestBody").GetProperty("content")
            .GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString();
        otpSchemaRef.Should().Be("#/components/schemas/VerifyEmailOtpRequest");

        var resend = paths.GetProperty("/api/auth/resend-verification").GetProperty("post");
        var resendResponses = resend.GetProperty("responses");
        foreach (var status in new[] { "202", "400", "429" })
            resendResponses.TryGetProperty(status, out _).Should().BeTrue($"resend must document {status}");
        resendResponses.TryGetProperty("200", out _).Should().BeFalse(
            "resend only returns the neutral 202 success");
        var resendBadRequest = resendResponses.GetProperty("400").GetProperty("content");
        resendBadRequest.TryGetProperty("application/problem+json", out _).Should().BeTrue();
        resendBadRequest.TryGetProperty("application/json", out _).Should().BeFalse(
            "resend never returns a service ProblemDetails with an account-specific reason");

        var schemas = doc.RootElement.GetProperty("components").GetProperty("schemas");
        var otpRequest = schemas.GetProperty("VerifyEmailOtpRequest");
        otpRequest.GetProperty("required").EnumerateArray().Select(e => e.GetString())
            .Should().BeEquivalentTo("email", "code");
        var otpExample = otpRequest.GetProperty("example");
        otpExample.GetProperty("email").GetString().Should().EndWith("@example.com");
        otpExample.GetProperty("code").GetString().Should().MatchRegex("^[0-9]{6}$");

        var resendRequest = schemas.GetProperty("ResendVerificationRequest");
        resendRequest.GetProperty("required").EnumerateArray().Select(e => e.GetString())
            .Should().BeEquivalentTo("email");
        resendRequest.GetProperty("example").GetProperty("email").GetString()
            .Should().EndWith("@example.com");

        // The OTP hash pepper is configuration-only and must never leak into the document.
        (await res.Content.ReadAsStringAsync()).Should().NotContain("OtpHashKey");
    }

    /// <summary>
    /// Every Auth POST route advertises the real validation response: HTTP 400 with the
    /// application/problem+json schema carrying field errors, stable code and traceId.
    /// </summary>
    [Fact]
    public async Task OpenApiDocument_DocumentsAuthValidationProblemEnvelope()
    {
        using var client = _factory.CreateClient();
        var res = await client.GetAsync("/swagger/v1/swagger.json");
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());

        var paths = doc.RootElement.GetProperty("paths");
        foreach (var path in new[]
        {
            "/api/auth/register",
            "/api/auth/register-with-company",
            "/api/auth/login",
            "/api/auth/verify-email",
            "/api/auth/verify-email/otp",
            "/api/auth/resend-verification",
            "/api/auth/forgot-password",
            "/api/auth/reset-password",
            "/api/auth/refresh",
        })
        {
            var responses = paths.GetProperty(path).GetProperty("post").GetProperty("responses");
            var badRequest = responses.GetProperty("400");
            badRequest.GetProperty("content").TryGetProperty("application/problem+json", out var media)
                .Should().BeTrue($"{path} must document application/problem+json");
            media.GetProperty("schema").GetProperty("$ref").GetString()
                .Should().Be("#/components/schemas/AuthValidationProblemDetails");
        }

        var schema = doc.RootElement.GetProperty("components").GetProperty("schemas")
            .GetProperty("AuthValidationProblemDetails");
        var properties = schema.GetProperty("properties");
        foreach (var standardField in new[] { "type", "title", "status", "detail", "instance", "errors" })
            properties.TryGetProperty(standardField, out _).Should().BeTrue(
                $"the validation schema must document {standardField}");
        properties.GetProperty("code").GetProperty("type").GetString().Should().Be("string");
        properties.GetProperty("traceId").GetProperty("type").GetString().Should().Be("string");
        properties.GetProperty("errors").GetProperty("type").GetString().Should().Be("object");
        properties.GetProperty("errors").GetProperty("additionalProperties")
            .GetProperty("type").GetString().Should().Be("array");
        properties.GetProperty("errors").GetProperty("additionalProperties")
            .GetProperty("items").GetProperty("type").GetString().Should().Be("string");
    }

    /// <summary>
    /// PR3: both recovery routes, their success/validation/service/limit responses, required
    /// non-nullable fields, write-only secrets and fake examples are documented exactly.
    /// </summary>
    [Fact]
    public async Task OpenApiDocument_DocumentsPasswordResetContracts()
    {
        using var client = _factory.CreateClient();
        var res = await client.GetAsync("/swagger/v1/swagger.json");
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await res.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);

        var paths = doc.RootElement.GetProperty("paths");
        var forgot = paths.GetProperty("/api/auth/forgot-password").GetProperty("post");
        var forgotResponses = forgot.GetProperty("responses");
        foreach (var status in new[] { "202", "400", "429" })
            forgotResponses.TryGetProperty(status, out _).Should().BeTrue($"forgot-password must document {status}");
        forgotResponses.TryGetProperty("200", out _).Should().BeFalse();
        forgotResponses.GetProperty("202").GetProperty("content").GetProperty("application/json")
            .GetProperty("schema").GetProperty("$ref").GetString()
            .Should().Be("#/components/schemas/ForgotPasswordResponse");
        var forgotBadRequest = forgotResponses.GetProperty("400").GetProperty("content");
        forgotBadRequest.TryGetProperty("application/problem+json", out var forgotValidation).Should().BeTrue();
        forgotValidation.GetProperty("schema").GetProperty("$ref").GetString()
            .Should().Be("#/components/schemas/AuthValidationProblemDetails");
        forgotBadRequest.TryGetProperty("application/json", out _).Should().BeFalse(
            "forgot-password has no service-level account-specific 400");

        var reset = paths.GetProperty("/api/auth/reset-password").GetProperty("post");
        var resetResponses = reset.GetProperty("responses");
        foreach (var status in new[] { "200", "400", "429" })
            resetResponses.TryGetProperty(status, out _).Should().BeTrue($"reset-password must document {status}");
        resetResponses.GetProperty("200").GetProperty("content").GetProperty("application/json")
            .GetProperty("schema").GetProperty("$ref").GetString()
            .Should().Be("#/components/schemas/ResetPasswordResponse");
        var resetBadRequest = resetResponses.GetProperty("400").GetProperty("content");
        resetBadRequest.TryGetProperty("application/problem+json", out var resetValidation).Should().BeTrue();
        resetValidation.GetProperty("schema").GetProperty("$ref").GetString()
            .Should().Be("#/components/schemas/AuthValidationProblemDetails");
        resetBadRequest.TryGetProperty("application/json", out var resetProblem).Should().BeTrue(
            "RESET_INVALID is a service-level application/json ProblemDetails");
        resetProblem.GetProperty("schema").GetProperty("$ref").GetString()
            .Should().Be("#/components/schemas/ProblemDetails");

        var forgotSchemaRef = forgot.GetProperty("requestBody").GetProperty("content")
            .GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString();
        forgotSchemaRef.Should().Be("#/components/schemas/ForgotPasswordRequest");
        var resetSchemaRef = reset.GetProperty("requestBody").GetProperty("content")
            .GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString();
        resetSchemaRef.Should().Be("#/components/schemas/ResetPasswordRequest");

        var schemas = doc.RootElement.GetProperty("components").GetProperty("schemas");
        var forgotRequest = schemas.GetProperty("ForgotPasswordRequest");
        forgotRequest.GetProperty("required").EnumerateArray().Select(e => e.GetString())
            .Should().BeEquivalentTo("email");
        AssertNotNullable(forgotRequest.GetProperty("properties").GetProperty("email"), "email");
        forgotRequest.GetProperty("example").GetProperty("email").GetString()
            .Should().EndWith("@example.com");

        var resetRequest = schemas.GetProperty("ResetPasswordRequest");
        resetRequest.GetProperty("required").EnumerateArray().Select(e => e.GetString())
            .Should().BeEquivalentTo("newPassword", "confirmPassword", "token");
        var resetProperties = resetRequest.GetProperty("properties");
        foreach (var secret in new[] { "token", "newPassword", "confirmPassword" })
        {
            var property = resetProperties.GetProperty(secret);
            AssertNotNullable(property, secret);
            property.GetProperty("writeOnly").GetBoolean().Should().BeTrue(
                $"{secret} is a write-only secret");
            property.GetProperty("description").GetString().Should().Contain("Write-only");
        }

        var example = resetRequest.GetProperty("example");
        example.GetProperty("token").GetString().Should().Be("PASTE_RESET_TOKEN_FROM_EMAIL");
        example.GetProperty("newPassword").GetString().Should().NotBeNullOrWhiteSpace();
        example.GetProperty("confirmPassword").GetString()
            .Should().Be(example.GetProperty("newPassword").GetString());
        body.Should().NotContain("ResetPasswordTokens");

        foreach (var responseType in new[] { "ForgotPasswordResponse", "ResetPasswordResponse" })
        {
            schemas.GetProperty(responseType).GetProperty("properties").EnumerateObject()
                .Select(property => property.Name).Should().Equal("message");
        }
    }

    private static void AssertNotNullable(JsonElement schema, string field)
    {
        if (schema.TryGetProperty("nullable", out var nullable))
            nullable.GetBoolean().Should().BeFalse($"{field} is required and must not be nullable");
    }

    private static string[] Values(JsonElement schema) =>
        schema.GetProperty("enum").EnumerateArray().Select(element => element.GetString()!).ToArray();
}
