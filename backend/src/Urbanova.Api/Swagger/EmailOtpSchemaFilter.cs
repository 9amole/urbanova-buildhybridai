using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;
using Urbanova.Application.Auth;

namespace Urbanova.Api.Swagger;

/// <summary>
/// PR2 request contract: both DTOs carry no DataAnnotations (rules live in FluentValidation),
/// so the required/non-nullable shape is declared here explicitly. Examples are fake and
/// non-usable: example.com addresses and placeholder codes only; no real address, token,
/// secret or credential is emitted in the document.
/// </summary>
public sealed class EmailOtpSchemaFilter : ISchemaFilter
{
    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        if (context.Type == typeof(VerifyEmailOtpRequest))
        {
            schema.Required = new HashSet<string>(StringComparer.Ordinal) { "email", "code" };
            SetNonNullable(schema, "email", "code");
            schema.Example = new OpenApiObject
            {
                ["email"] = new OpenApiString("ana.silva@example.com"),
                ["code"] = new OpenApiString("123456"),
            };
        }
        else if (context.Type == typeof(ResendVerificationRequest))
        {
            schema.Required = new HashSet<string>(StringComparer.Ordinal) { "email" };
            SetNonNullable(schema, "email");
            schema.Example = new OpenApiObject
            {
                ["email"] = new OpenApiString("ana.silva@example.com"),
            };
        }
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
