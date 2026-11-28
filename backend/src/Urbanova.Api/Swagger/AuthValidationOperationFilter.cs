using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;
using Urbanova.Api.Controllers;
using Urbanova.Api.Validation;

namespace Urbanova.Api.Swagger;

/// <summary>
/// Auth-scoped OpenAPI correction. The controller-level <c>[Produces("application/json")]</c>
/// metadata makes Swashbuckle label every Auth response as JSON, including the validation
/// response that is actually emitted as <c>application/problem+json</c>. This filter adds the
/// real validation media type/schema for the Auth POST operations and keeps the
/// application/json 400 documented only where Auth can actually return a service
/// ProblemDetails (register, register-with-company, verify-email, verify-email/otp).
/// </summary>
public sealed class AuthValidationOperationFilter : IOperationFilter
{
    private static readonly HashSet<string> ServiceProblemActions =
        ["Register", "RegisterWithCompany", "VerifyEmail", "VerifyEmailOtp", "ResetPassword"];

    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var httpMethod = context.ApiDescription.HttpMethod;
        if (context.MethodInfo.DeclaringType != typeof(AuthController)
            || string.IsNullOrEmpty(httpMethod)
            || !HttpMethods.IsPost(httpMethod))
        {
            return;
        }

        if (!operation.Responses.TryGetValue(
                StatusCodes.Status400BadRequest.ToString(System.Globalization.CultureInfo.InvariantCulture),
                out var response))
        {
            return;
        }

        var validationSchema = context.SchemaGenerator.GenerateSchema(
            typeof(AuthValidationProblemDetails), context.SchemaRepository);

        response.Content.Remove("application/json");
        response.Content[AuthValidationProblemFactory.ContentType] = new OpenApiMediaType
        {
            Schema = validationSchema,
        };

        if (ServiceProblemActions.Contains(context.MethodInfo.Name))
        {
            response.Content["application/json"] = new OpenApiMediaType
            {
                Schema = context.SchemaGenerator.GenerateSchema(
                    typeof(ProblemDetails), context.SchemaRepository),
            };
        }
    }
}
