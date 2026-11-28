using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Urbanova.Application.PipelineIntegration;

namespace Urbanova.Api.Swagger;

/// <summary>
/// Pure, testable OpenAPI schema/description builders for the public analysis endpoints. Kept
/// free of <c>SchemaFilterContext</c>/<c>OperationFilterContext</c> so the closed request
/// contract, the status projection and the documented response sets can be asserted directly in
/// unit tests, while <see cref="PipelineAnalysisOperationFilter"/> applies them to the generated
/// document.
/// </summary>
public static class PipelineAnalysisSchemas
{
    /// <summary>Closed six-field scientific request schema: only <c>site_geojson</c> is required.</summary>
    public static OpenApiSchema CreateScientificRequestSchema()
    {
        var schema = new OpenApiSchema
        {
            Type = "object",
            AdditionalPropertiesAllowed = false,
            Description = "Closed scientific analysis request (BACKEND_API_SPEC.md §1). Exactly these "
                + "six members; unknown, duplicate or wrong-typed members are rejected. The contract "
                + "has no project, job or schema fields.",
        };

        schema.Properties["site_geojson"] = new OpenApiSchema
        {
            Type = "object",
            Nullable = false,
            AdditionalPropertiesAllowed = true,
            Description =
                "GeoJSON Feature or a FeatureCollection containing exactly one Feature; multiple "
                + "Features are not supported. Geometry must be Polygon or MultiPolygon in WGS84 "
                + "longitude/latitude order; an explicit crs member is rejected (WGS84 is assumed). "
                + "Required Feature properties: site_id (max 128 characters), site_name (max 256 "
                + "characters), governorate (max 128 characters) and district (max 128 characters). "
                + "At most 200,000 coordinate positions across the site geometry. Topology, winding "
                + "order, self-intersection and scientific site-area limits are not validated in "
                + "this phase.",
        };
        schema.Properties["grid_resolution_m"] = new OpenApiSchema
        {
            Type = "number",
            Format = "double",
            Nullable = true,
            Minimum = (decimal)PipelineRequestLimits.MinGridResolutionM,
            Maximum = (decimal)PipelineRequestLimits.MaxGridResolutionM,
            Default = new OpenApiDouble(30),
            Description = "Grid cell size in metres. Absent or null defaults to 30; if present it "
                + "must be a finite JSON number between 10 and 1000 (inclusive); quoted numeric "
                + "literals are rejected.",
        };
        schema.Properties["analysis_year"] = new OpenApiSchema
        {
            Type = "integer",
            Format = "int32",
            Nullable = true,
            Minimum = PipelineRequestLimits.MinAnalysisYear,
            Maximum = PipelineRequestLimits.MaxAnalysisYear,
            Description = "Satellite scene search year. Absent or null defaults to the current UTC "
                + "year (resolved per request, never a fixed calendar year). If present it must be a "
                + "plain integer between 2013 and 2030 (inclusive); quoted numeric literals are "
                + "rejected.",
        };
        schema.Properties["analysis_month"] = new OpenApiSchema
        {
            Type = "integer",
            Format = "int32",
            Nullable = true,
            Minimum = 1,
            Maximum = 12,
            Description = "Analysis month (1-12). Absent or null defaults to the current UTC month.",
        };
        schema.Properties["clip_to_boundary"] = new OpenApiSchema
        {
            Type = "boolean",
            Nullable = true,
            Default = new OpenApiBoolean(false),
            Description = "Clip grid cells to the site boundary. Absent or null defaults to false.",
        };
        schema.Properties["data_confidence_override"] = new OpenApiSchema
        {
            Type = "string",
            Nullable = true,
            Description = "Reserved field. Missing and null are accepted; every non-null value is "
                + "rejected in this phase (422 PIPELINE_REQUEST_CONFIDENCE_OVERRIDE_FORBIDDEN). "
                + "HIGH/MEDIUM/LOW are not accepted values for this field.",
        };

        schema.Required = new HashSet<string>(StringComparer.Ordinal) { "site_geojson" };
        return schema;
    }

    /// <summary>Closed seven-field status projection schema (snake_case names, lowercase status).</summary>
    public static OpenApiSchema CreateStatusResponseSchema()
    {
        var schema = new OpenApiSchema
        {
            Type = "object",
            AdditionalPropertiesAllowed = false,
            Description = "Analysis job status projection.",
        };

        schema.Properties["job_id"] = new OpenApiSchema { Type = "string", Format = "uuid" };
        schema.Properties["project_id"] = new OpenApiSchema { Type = "string", Format = "uuid" };
        schema.Properties["status"] = new OpenApiSchema
        {
            Type = "string",
            Enum = new List<IOpenApiAny>
            {
                new OpenApiString("queued"),
                new OpenApiString("running"),
                new OpenApiString("succeeded"),
                new OpenApiString("failed"),
            },
        };
        schema.Properties["created_at"] = new OpenApiSchema { Type = "string", Format = "date-time" };
        schema.Properties["updated_at"] = new OpenApiSchema { Type = "string", Format = "date-time" };
        schema.Properties["has_result"] = new OpenApiSchema { Type = "boolean" };
        schema.Properties["row_version"] = new OpenApiSchema
        {
            Type = "string",
            Description = "Base64 concurrency token from the persistence row.",
        };

        schema.Required = new HashSet<string>(StringComparer.Ordinal)
        {
            "job_id", "project_id", "status", "created_at", "updated_at", "has_result", "row_version",
        };

        return schema;
    }

    /// <summary>
    /// Closed four-field <c>202 Accepted</c> submission response. It deliberately exposes no
    /// request JSON, hash, mode, credentials, row version, completion time or result body.
    /// </summary>
    public static OpenApiSchema CreateAcceptedResponseSchema()
    {
        var schema = new OpenApiSchema
        {
            Type = "object",
            AdditionalPropertiesAllowed = false,
            Description = "Durable analysis-job submission acknowledgement. Exactly these four fields.",
        };

        schema.Properties["job_id"] = new OpenApiSchema { Type = "string", Format = "uuid" };
        schema.Properties["status"] = new OpenApiSchema
        {
            Type = "string",
            Description = "Lifecycle status: queued for a new job; queued or running for an " +
                "idempotent replay of an already-active job.",
            Enum = new List<IOpenApiAny>
            {
                new OpenApiString("queued"),
                new OpenApiString("running"),
            },
        };
        schema.Properties["status_url"] = new OpenApiSchema
        {
            Type = "string",
            Description = "Relative path of the status projection (/api/v1/analysis/status/{job_id}).",
        };
        schema.Properties["result_url"] = new OpenApiSchema
        {
            Type = "string",
            Description = "Relative path of the result endpoint (/api/v1/analysis/result/{job_id}). " +
                "A queued job answers 409 ANALYSIS_NOT_READY until a later execution phase stores a result.",
        };

        schema.Required = new HashSet<string>(StringComparer.Ordinal)
        {
            "job_id", "status", "status_url", "result_url",
        };

        return schema;
    }

    /// <summary>ProblemDetails shape used by every error response (code + traceId extensions).</summary>
    public static OpenApiSchema CreateProblemDetailsSchema()
    {
        var schema = new OpenApiSchema
        {
            Type = "object",
            AdditionalPropertiesAllowed = true,
            Description = "RFC 7807 problem details with code and traceId extensions.",
        };

        schema.Properties["type"] = new OpenApiSchema { Type = "string", Format = "uri" };
        schema.Properties["title"] = new OpenApiSchema { Type = "string" };
        schema.Properties["status"] = new OpenApiSchema { Type = "integer", Format = "int32" };
        schema.Properties["detail"] = new OpenApiSchema { Type = "string" };
        schema.Properties["instance"] = new OpenApiSchema { Type = "string" };
        schema.Properties["code"] = new OpenApiSchema { Type = "string" };
        schema.Properties["traceId"] = new OpenApiSchema { Type = "string" };
        schema.Properties["errors"] = new OpenApiSchema
        {
            Type = "array",
            Description = "Request findings (code/path/message) when the request payload was rejected.",
            Items = new OpenApiSchema
            {
                Type = "object",
                AdditionalPropertiesAllowed = false,
                Properties = new Dictionary<string, OpenApiSchema>(StringComparer.Ordinal)
                {
                    ["code"] = new OpenApiSchema { Type = "string" },
                    ["path"] = new OpenApiSchema { Type = "string" },
                    ["message"] = new OpenApiSchema { Type = "string" },
                },
            },
        };

        return schema;
    }

    /// <summary>
    /// Documented responses of <c>POST /api/v1/analysis/run</c>. A new submission creates one
    /// durable queued job and returns 202 with a Location header; an identical active submission
    /// reuses the existing job. Execution is owned by a later phase, so no 200 result is possible.
    /// </summary>
    public static readonly (int Status, string Description)[] RunResponses =
    [
        (202, "Accepted — a durable queued analysis job was created (or the identical queued/running "
            + "job was reused). The Location header carries the status URL. No pipeline execution "
            + "occurs in this phase."),
        (400, "PROJECT_ID_REQUIRED / PROJECT_ID_INVALID, or structural request errors "
            + "(PIPELINE_REQUEST_JSON_INVALID / _ROOT_INVALID / _UNKNOWN_FIELD / _DUPLICATE_FIELD / _FIELD_TYPE_INVALID)."),
        (401, "Authentication required (framework JWT challenge; no ProblemDetails body)."),
        (403, "PROJECT_FORBIDDEN — the project exists but belongs to another user."),
        (404, "PROJECT_NOT_FOUND — the project does not exist (request validation runs first)."),
        (413, "PIPELINE_REQUEST_TOO_LARGE — payload above the 4 MiB operational limit."),
        (422, "Contract-invalid request: PIPELINE_REQUEST_TOO_COMPLEX or any other PIPELINE_REQUEST_* contract violation."),
        (429, "Rate limit exceeded (10 requests per minute per user, including idempotent replays); "
            + "framework rejection, no ProblemDetails body."),
        (500, "INTERNAL_ERROR — the submission could not be persisted; no job details are exposed."),
    ];

    /// <summary>Documented responses of <c>GET /api/v1/analysis/status/{job_id}</c>.</summary>
    public static readonly (int Status, string Description)[] StatusResponses =
    [
        (200, "Analysis job status projection."),
        (401, "Authentication required (framework JWT challenge; no ProblemDetails body)."),
        (403, "ANALYSIS_JOB_FORBIDDEN — the job belongs to another user's project."),
        (404, "ANALYSIS_JOB_NOT_FOUND — the job does not exist. A malformed job id fails route "
            + "matching and yields a bodyless framework 404."),
        (500, "INTERNAL_ERROR — the job carries an unknown persisted status value."),
    ];

    /// <summary>Documented responses of <c>GET /api/v1/analysis/result/{job_id}</c>.</summary>
    public static readonly (int Status, string Description)[] ResultResponses =
    [
        (200, "Validated pipeline response (schema 2.0) served as the response root."),
        (401, "Authentication required (framework JWT challenge; no ProblemDetails body)."),
        (403, "ANALYSIS_JOB_FORBIDDEN — the job belongs to another user's project."),
        (404, "ANALYSIS_JOB_NOT_FOUND — the job does not exist. A malformed job id fails route "
            + "matching and yields a bodyless framework 404."),
        (409, "ANALYSIS_NOT_READY (queued/running) or ANALYSIS_FAILED (failed) — no servable result."),
        (500, "Stored-result failures (ANALYSIS_RESULT_*) or INTERNAL_ERROR."),
    ];
}
