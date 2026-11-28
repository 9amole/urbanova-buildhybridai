using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;
using Urbanova.Application.Auth;

namespace Urbanova.Api.Swagger;

/// <summary>
/// Register example shows only what a caller really needs (email/password/displayName).
/// <c>companyId</c> stays in the request schema (optional link to an existing company)
/// but is omitted from the sample so Swagger UI no longer renders its placeholder GUID.
/// Registration behavior is untouched — this only shapes the generated example.
/// </summary>
public sealed class RegisterRequestSchemaFilter : ISchemaFilter
{
    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        if (context.Type != typeof(RegisterRequest))
            return;

        schema.Example = new OpenApiObject
        {
            ["email"] = new OpenApiString("sarah.new@urbanova.io"),
            ["password"] = new OpenApiString("Password123!"),
            ["displayName"] = new OpenApiString("Sarah Jenkins"),
        };
    }
}
