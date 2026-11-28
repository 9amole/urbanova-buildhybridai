namespace Urbanova.Api.Swagger;

/// <summary>
/// OpenAPI-only shape of the Auth validation response. It mirrors the runtime
/// <see cref="Microsoft.AspNetCore.Mvc.ValidationProblemDetails"/> plus the stable
/// <c>code</c>/<c>traceId</c> extensions, giving Swagger an accurate schema for
/// <c>application/problem+json</c> without changing response construction.
/// </summary>
public sealed class AuthValidationProblemDetails
{
    public string Type { get; init; } = "https://urbanova.local/errors/validation_failed";
    public string Title { get; init; } = "VALIDATION_FAILED";
    public int Status { get; init; } = StatusCodes.Status400BadRequest;
    public string Detail { get; init; } = "One or more fields are invalid.";
    public string Instance { get; init; } = string.Empty;
    public IDictionary<string, string[]> Errors { get; init; } = new Dictionary<string, string[]>();
    public string Code { get; init; } = "VALIDATION_FAILED";
    public string TraceId { get; init; } = string.Empty;
}
