using System.Text.Json;
using FluentAssertions;
using Urbanova.Application.Auth;

namespace Urbanova.UnitTests;

/// <summary>
/// PR2 trace-log redaction: MVC formats action arguments via ToString(), so the OTP request must
/// never expose the raw code or the account email through that path. The wire contract (JSON
/// names, values, model binding and validation inputs) must remain exactly as before.
/// </summary>
public sealed class AuthModelSecrecyTests
{
    [Fact]
    public void VerifyEmailOtpRequest_ToString_RedactsCodeAndEmail()
    {
        var request = new VerifyEmailOtpRequest("user@example.com", "123456");

        var text = request.ToString();

        text.Should().NotContain("123456", "the raw OTP must never be formatted");
        text.Should().NotContain("user@example.com", "the account email must not be exposed unnecessarily");
        request.Code.Should().Be("123456", "the bound wire value is unchanged");
        request.Email.Should().Be("user@example.com", "the bound wire value is unchanged");
    }

    [Fact]
    public void VerifyEmailOtpRequest_JsonContract_IsUnchangedByRedaction()
    {
        var request = new VerifyEmailOtpRequest("user@example.com", "123456");

        var json = JsonSerializer.Serialize(
            request, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        json.Should().Be("{\"email\":\"user@example.com\",\"code\":\"123456\"}");
    }

    [Fact]
    public void ForgotPasswordRequest_ToString_RedactsEmail_AndJsonIsUnchanged()
    {
        var request = new ForgotPasswordRequest("user@example.com");

        request.ToString().Should().NotContain("user@example.com");
        request.Email.Should().Be("user@example.com");

        JsonSerializer.Serialize(request, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            .Should().Be("{\"email\":\"user@example.com\"}");
    }

    [Fact]
    public void ResetPasswordRequest_ToString_RedactsAllSecrets_AndJsonIsUnchanged()
    {
        var request = new ResetPasswordRequest(
            "opaque-reset-token-value", "N3w!Passw0rd", "N3w!Passw0rd");

        var text = request.ToString();
        text.Should().NotContain("opaque-reset-token-value")
            .And.NotContain("N3w!Passw0rd");
        request.Token.Should().Be("opaque-reset-token-value");
        request.NewPassword.Should().Be("N3w!Passw0rd");
        request.ConfirmPassword.Should().Be("N3w!Passw0rd");

        JsonSerializer.Serialize(request, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            .Should().Be(
                "{\"token\":\"opaque-reset-token-value\",\"newPassword\":\"N3w!Passw0rd\"," +
                "\"confirmPassword\":\"N3w!Passw0rd\"}");
    }

    [Fact]
    public void PasswordResetRecords_PreservePositionalEquality()
    {
        new ForgotPasswordRequest("a@example.com")
            .Should().Be(new ForgotPasswordRequest("a@example.com"));
        new ResetPasswordRequest("token", "Str0ng!Pass1", "Str0ng!Pass1")
            .Should().Be(new ResetPasswordRequest("token", "Str0ng!Pass1", "Str0ng!Pass1"));
    }
}
