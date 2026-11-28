using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;
using Urbanova.Application.Auth;
using Urbanova.Application.Companies;

namespace Urbanova.Api.Swagger;

/// <summary>
/// Multi-step registration contract: the request example uses only offered Product values
/// (never the legacy ones), the offered value lists render as enums so new clients can
/// never pick a legacy option from Swagger UI, and the write-only confirmation plus the
/// optional LinkedIn URL are described. The schema lives on the DTO; this filter only
/// documents it.
/// </summary>
public sealed class RegisterWithCompanyRequestSchemaFilter : ISchemaFilter
{
    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        // Nested step-2 DTO: the parent references this component, so the enums and the
        // required list must live on its own schema (mutating the parent's $ref stub
        // would be discarded during serialization).
        if (context.Type == typeof(CompanyRegistrationRequest))
        {
            schema.Required = new HashSet<string>(StringComparer.Ordinal)
            {
                "name", "companyType", "companySize", "industry", "country", "city",
            };
            SetNonNullable(schema, "name", "companyType", "companySize", "industry", "country", "city");
            SetEnum(schema, "companyType", CompanyAttributeValues.CompanyTypes);
            SetEnum(schema, "companySize", CompanyAttributeValues.CompanySizes);
            SetEnum(schema, "industry", CompanyAttributeValues.Industries);
            return;
        }

        if (context.Type != typeof(RegisterWithCompanyRequest))
            return;

        schema.Example = new OpenApiObject
        {
            ["fullName"] = new OpenApiString("Ana Silva"),
            ["email"] = new OpenApiString("ana@example.com"),
            ["password"] = new OpenApiString("[password]"),
            ["confirmPassword"] = new OpenApiString("[confirm-password]"),
            ["phoneNumber"] = new OpenApiString("+1 555 010 2030"),
            ["role"] = new OpenApiString("Site Engineer"),
            ["linkedIn"] = new OpenApiString("https://www.linkedin.com/in/ana-silva"),
            ["company"] = new OpenApiObject
            {
                ["name"] = new OpenApiString("Greenline Urban Consulting"),
                ["companyType"] = new OpenApiString("Engineering Firm"),
                ["companySize"] = new OpenApiString("11-50"),
                ["industry"] = new OpenApiString("Construction"),
                ["country"] = new OpenApiString("United Arab Emirates"),
                ["city"] = new OpenApiString("Dubai"),
                ["address"] = new OpenApiString("100 Sheikh Zayed Road"),
                ["website"] = new OpenApiString("https://greenline.example.com"),
            },
        };

        if (schema.Properties.TryGetValue("confirmPassword", out var confirmPassword))
        {
            confirmPassword.WriteOnly = true;
            confirmPassword.Description =
                "Write-only confirmation of password. Must match password exactly (whitespace counts); " +
                "never stored, returned or logged.";
        }

        if (schema.Properties.TryGetValue("linkedIn", out var linkedIn))
        {
            linkedIn.Description =
                "Optional HTTPS LinkedIn personal profile URL (linkedin.com or a subdomain, path /in/<profile>).";
        }

        // The DTO carries no DataAnnotations (rules live in FluentValidation), so the
        // required/optional shape is declared here explicitly: the six required personal
        // fields; company address/website stay optional.
        schema.Required = new HashSet<string>(StringComparer.Ordinal)
        {
            "fullName", "email", "password", "confirmPassword", "role", "company",
        };
        SetNonNullable(schema, "fullName", "email", "password", "confirmPassword", "role");

        // Offered Product values only: legacy values remain accepted by the API for
        // backward compatibility but are deliberately not advertised here.
        SetEnum(schema, "role", UserRoleValues.Offered);
    }

    private static void SetNonNullable(OpenApiSchema schema, params string[] properties)
    {
        foreach (var property in properties)
        {
            if (schema.Properties.TryGetValue(property, out var target))
                target.Nullable = false;
        }
    }

    private static void SetEnum(OpenApiSchema schema, string property, IReadOnlyList<string> values)
    {
        if (schema.Properties.TryGetValue(property, out var target))
            target.Enum = values.Select(value => (IOpenApiAny)new OpenApiString(value)).ToList();
    }
}
