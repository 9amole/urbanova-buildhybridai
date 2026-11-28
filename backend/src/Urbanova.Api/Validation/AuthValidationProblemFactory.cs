using Microsoft.AspNetCore.Mvc;

namespace Urbanova.Api.Validation;

/// <summary>
/// Builds the single validation ProblemDetails envelope used by the Auth controller. Both
/// FluentValidation failures and automatic <c>[ApiController]</c> model-state failures flow
/// through this factory so their status, media type, extensions and field errors cannot drift.
/// </summary>
public static class AuthValidationProblemFactory
{
    public const string Code = "VALIDATION_FAILED";
    public const string Type = "https://urbanova.local/errors/validation_failed";
    public const string Detail = "One or more fields are invalid.";
    public const string ContentType = "application/problem+json";

    public static JsonResult Create(
        HttpContext httpContext,
        IEnumerable<KeyValuePair<string, string[]>> errors)
    {
        var details = new ValidationProblemDetails(
            errors.ToDictionary(
                error => error.Key,
                error => error.Value,
                StringComparer.Ordinal))
        {
            Status = StatusCodes.Status400BadRequest,
            Title = Code,
            Type = Type,
            Detail = Detail,
            Instance = httpContext.Request.Path.ToString(),
            Extensions =
            {
                ["traceId"] = httpContext.TraceIdentifier,
                ["code"] = Code,
            },
        };

        return new JsonResult(details)
        {
            StatusCode = StatusCodes.Status400BadRequest,
            ContentType = ContentType,
        };
    }
}
