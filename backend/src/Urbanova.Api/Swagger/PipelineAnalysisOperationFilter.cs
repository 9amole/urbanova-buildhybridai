using System.Globalization;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;
using Urbanova.Api.Analysis;
using Urbanova.Application.PipelineIntegration;

namespace Urbanova.Api.Swagger;

/// <summary>
/// OpenAPI shape for the public analysis endpoints. The run operation documents the closed
/// six-field request contract (only <c>site_geojson</c> required, <c>additionalProperties:
/// false</c>), the required <c>X-Project-Id</c> header, the 202 durable-submission acknowledgement
/// with its <c>Location</c> header, and the 400/401/403/404/413/422/429/500 failure set. The
/// status/result operations document the read-side projections. The operations are matched by
/// exact route + method, so legacy analysis operations are untouched.
/// </summary>
public sealed class PipelineAnalysisOperationFilter : IOperationFilter
{
    private const string RunRelativePath = "api/v1/analysis/run";
    private const string StatusRelativePath = "api/v1/analysis/status/{job_id}";
    private const string ResultRelativePath = "api/v1/analysis/result/{job_id}";

    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(context);

        var relativePath = context.ApiDescription.RelativePath;
        var httpMethod = context.ApiDescription.HttpMethod;

        if (string.IsNullOrEmpty(relativePath) || string.IsNullOrEmpty(httpMethod))
        {
            return;
        }

        if (HttpMethods.IsPost(httpMethod) && Matches(relativePath, RunRelativePath))
        {
            ApplyRun(operation);
        }
        else if (HttpMethods.IsGet(httpMethod) && Matches(relativePath, StatusRelativePath))
        {
            ApplyStatus(operation);
        }
        else if (HttpMethods.IsGet(httpMethod) && Matches(relativePath, ResultRelativePath))
        {
            ApplyResult(operation, context);
        }
    }

    private static void ApplyRun(OpenApiOperation operation)
    {
        operation.RequestBody = new OpenApiRequestBody
        {
            Required = true,
            Description = "Closed scientific analysis request (BACKEND_API_SPEC.md §1). "
                + "Operational restrictions: maximum UTF-8 body size 4 MiB; maximum JSON depth 64; "
                + "duplicate JSON properties, unknown root fields, comments, trailing commas, quoted "
                + "numeric values, NaN and Infinity are all rejected. A FeatureCollection must "
                + "contain exactly one Feature. A valid request persists one queued AnalysisJob "
                + "(or reuses the identical active job) and returns 202; it does not execute the "
                + "pipeline.",
            Content = new Dictionary<string, OpenApiMediaType>(StringComparer.Ordinal)
            {
                ["application/json"] = new OpenApiMediaType
                {
                    Schema = PipelineAnalysisSchemas.CreateScientificRequestSchema(),
                },
            },
        };

        operation.Parameters.Add(new OpenApiParameter
        {
            Name = ProjectIdHeader.HeaderName,
            In = ParameterLocation.Header,
            Required = true,
            Description = "GUID of the project the analysis request belongs to. Never carried in the request body.",
            Schema = new OpenApiSchema { Type = "string", Format = "uuid" },
        });

        // Replaces any inferred responses with the exact documented set: 202 plus failures.
        var responses = BuildResponses(
            PipelineAnalysisSchemas.RunResponses,
            PipelineAnalysisSchemas.CreateAcceptedResponseSchema());

        responses["202"].Headers["Location"] = new OpenApiHeader
        {
            Required = true,
            Description = "Relative status URL (/api/v1/analysis/status/{job_id}) for the accepted job.",
            Schema = new OpenApiSchema { Type = "string" },
        };

        operation.Responses = responses;
    }

    private static void ApplyStatus(OpenApiOperation operation)
        => operation.Responses = BuildResponses(
            PipelineAnalysisSchemas.StatusResponses,
            PipelineAnalysisSchemas.CreateStatusResponseSchema());

    private static void ApplyResult(OpenApiOperation operation, OperationFilterContext context)
        => operation.Responses = BuildResponses(
            PipelineAnalysisSchemas.ResultResponses,
            context.SchemaGenerator.GenerateSchema(typeof(PipelineAnalysisResponse), context.SchemaRepository));

    private static OpenApiResponses BuildResponses(
        (int Status, string Description)[] specifications,
        OpenApiSchema? successSchema)
    {
        var responses = new OpenApiResponses();

        foreach (var (status, description) in specifications)
        {
            var response = new OpenApiResponse { Description = description };

            if (status is StatusCodes.Status200OK or StatusCodes.Status202Accepted
                && successSchema is not null)
            {
                response.Content["application/json"] = new OpenApiMediaType { Schema = successSchema };
            }
            else if (status == StatusCodes.Status401Unauthorized)
            {
                // Framework-generated JWT challenge: the runtime response has no ProblemDetails
                // body, so the document must not claim one.
            }
            else if (status == StatusCodes.Status429TooManyRequests)
            {
                // Framework-generated rate-limiter rejection: bodyless. The framework limiter
                // writes no Retry-After header (verified against the running runtime and the
                // framework source), so none is documented and no ProblemDetails body is
                // claimed either.
            }
            else if (status >= StatusCodes.Status400BadRequest)
            {
                response.Content[AnalysisProblemDetails.ContentType] = new OpenApiMediaType
                {
                    Schema = PipelineAnalysisSchemas.CreateProblemDetailsSchema(),
                };
            }

            responses[status.ToString(CultureInfo.InvariantCulture)] = response;
        }

        return responses;
    }

    private static bool Matches(string relativePath, string expected)
        => string.Equals(relativePath.Trim('/'), expected, StringComparison.OrdinalIgnoreCase);
}
