using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;
using Urbanova.Application.Auth;
using Urbanova.Application.Organizations;

namespace Urbanova.Api.Swagger;

/// <summary>
/// PR3 request contracts. The DTOs carry no DataAnnotations (rules live in FluentValidation),
/// so required/non-nullable shape and the write-only secret fields are declared explicitly.
/// Examples are fake/non-usable placeholders; no real address, reset token or credential is
/// emitted in the document.
/// </summary>
public sealed class PasswordResetSchemaFilter : ISchemaFilter
{
    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        if (context.Type == typeof(ForgotPasswordRequest))
        {
            schema.Required = new HashSet<string>(StringComparer.Ordinal) { "email" };
            SetNonNullable(schema, "email");
            schema.Example = new OpenApiObject
            {
                ["email"] = new OpenApiString("ana.silva@example.com"),
            };
        }
        else if (context.Type == typeof(ResetPasswordRequest))
        {
            schema.Required = new HashSet<string>(StringComparer.Ordinal)
            {
                "token", "newPassword", "confirmPassword",
            };
            SetNonNullable(schema, "token", "newPassword", "confirmPassword");
            SetSecret(schema, "token",
                "Single-use reset token from the delivered email link. Write-only; never returned, persisted " +
                "in plaintext or logged.");
            SetSecret(schema, "newPassword",
                "New password (8-100 characters plus the configured Identity complexity policy). Write-only; " +
                "never trimmed, returned or logged.");
            SetSecret(schema, "confirmPassword",
                "Must match newPassword exactly (whitespace counts). Write-only; never stored, returned or logged.");
            schema.Example = new OpenApiObject
            {
                ["token"] = new OpenApiString("PASTE_RESET_TOKEN_FROM_EMAIL"),
                ["newPassword"] = new OpenApiString("NewPass123!"),
                ["confirmPassword"] = new OpenApiString("NewPass123!"),
            };
        }
        else if (context.Type == typeof(AcceptInvitationRequest))
        {
            schema.Required = new HashSet<string>(StringComparer.Ordinal) { "token" };
            SetSecret(schema, "token",
                "Single-use invitation token from the email link fragment. Write-only; never returned, " +
                "persisted in plaintext, logged, or placed in an API URL.");
            schema.Example = new OpenApiObject
            {
                ["token"] = new OpenApiString("PASTE_INVITATION_TOKEN_FROM_EMAIL"),
            };
        }
    }

    private static void SetSecret(OpenApiSchema schema, string property, string description)
    {
        if (!schema.Properties.TryGetValue(property, out var target))
            return;
        target.Nullable = false;
        target.WriteOnly = true;
        target.Description = description;
    }

    private static void SetNonNullable(OpenApiSchema schema, params string[] properties)
    {
        foreach (var property in properties)
        {
            if (schema.Properties.TryGetValue(property, out var target))
                target.Nullable = false;
        }
    }
}
