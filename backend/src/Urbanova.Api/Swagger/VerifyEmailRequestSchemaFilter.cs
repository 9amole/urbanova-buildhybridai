using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;
using Urbanova.Application.Auth;

namespace Urbanova.Api.Swagger;

/// <summary>
/// Verify-email example shows a clearly non-usable placeholder token (never a real one):
/// the actual value is the single-use token from the delivered email link.
/// </summary>
public sealed class VerifyEmailRequestSchemaFilter : ISchemaFilter
{
    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        if (context.Type != typeof(VerifyEmailRequest))
            return;

        schema.Example = new OpenApiObject
        {
            ["token"] = new OpenApiString("PASTE_VERIFICATION_TOKEN_FROM_EMAIL"),
        };
    }
}
