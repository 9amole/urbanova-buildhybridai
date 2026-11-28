using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Urbanova.Application.AnalysisJobs;
using Urbanova.Application.PipelineIntegration;

namespace Urbanova.Api.Analysis;

/// <summary>
/// One request finding as exposed in the ProblemDetails <c>errors</c> extension. Exactly three
/// members — <c>code</c>, <c>path</c>, <c>message</c> — and nothing else: no raw payload values,
/// no geometry and no parser internals.
/// </summary>
public sealed class PipelineRequestErrorEntry
{
    [JsonPropertyName("code")]
    public required string Code { get; init; }

    [JsonPropertyName("path")]
    public required string Path { get; init; }

    [JsonPropertyName("message")]
    public required string Message { get; init; }
}

/// <summary>
/// ProblemDetails factory for the analysis endpoints. Mirrors the established API conventions:
/// <c>https://urbanova.local/errors/{code_lowercase}</c> type, a stable human-readable title, the
/// request path as instance, and the <c>code</c> + <c>traceId</c> extensions on every problem.
/// The stable machine code is never the title: it always travels in the <c>code</c> extension.
/// </summary>
public static class AnalysisProblemDetails
{
    /// <summary>
    /// Controlled ProblemDetails action result: explicit status code and an explicit
    /// <c>application/problem+json</c> content type, so every controlled analysis failure
    /// (400/403/404/409/413/422/500) matches the documented media type regardless of the
    /// request's Accept header or the controller's declared produces metadata.
    /// </summary>
    public static ObjectResult Result(ProblemDetails problem)
    {
        ArgumentNullException.ThrowIfNull(problem);

        return new ObjectResult(problem)
        {
            StatusCode = problem.Status ?? StatusCodes.Status500InternalServerError,
            ContentTypes = { ContentType },
        };
    }

    /// <summary>The controlled error media type used by every analysis ProblemDetails response.</summary>
    public const string ContentType = "application/problem+json";

    public static ProblemDetails Create(string code, string detail, int status, HttpContext context)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentNullException.ThrowIfNull(context);

        return new ProblemDetails
        {
            Type = $"https://urbanova.local/errors/{code.ToLowerInvariant()}",
            Title = TitleFor(code),
            Status = status,
            Detail = detail,
            Instance = context.Request.Path,
            Extensions =
            {
                ["traceId"] = context.TraceIdentifier,
                ["code"] = code,
            },
        };
    }

    /// <summary>
    /// Stable human-readable title for a problem code. Titles are fixed safe strings (never raw
    /// values) and are deliberately different from the machine code; unknown codes map to the
    /// request-invalid category so no internal code text is ever exposed as a title.
    /// </summary>
    public static string TitleFor(string code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);

        return code switch
        {
            ProjectIdHeader.RequiredCode => "Project header required",
            ProjectIdHeader.InvalidCode => "Invalid project header",
            AnalysisJobErrorCodes.ProjectNotFound => "Project not found",
            AnalysisJobErrorCodes.ProjectForbidden or AnalysisJobErrorCodes.JobForbidden => "Forbidden",
            AnalysisJobErrorCodes.JobNotFound => "Analysis job not found",
            AnalysisJobErrorCodes.NotReady => "Analysis not ready",
            AnalysisJobErrorCodes.JobFailed => "Analysis failed",
            AnalysisJobErrorCodes.ResultMissing => "Analysis result missing",
            AnalysisJobErrorCodes.ResultIntegrityFailed => "Analysis result integrity failure",
            AnalysisJobErrorCodes.ResultMalformed or AnalysisJobErrorCodes.ResultInvalid
                => "Stored analysis result is invalid",
            AnalysisJobErrorCodes.ResultSchemaUnsupported => "Unsupported analysis result schema",
            AnalysisJobErrorCodes.InternalError => "Internal server error",
            PipelineRequestValidationCodes.JsonInvalid or PipelineRequestValidationCodes.RootInvalid
                => "Invalid analysis request JSON",
            PipelineRequestValidationCodes.TooLarge => "Request too large",
            PipelineRequestValidationCodes.TooComplex => "Analysis request too complex",
            _ when code.StartsWith("PIPELINE_REQUEST_", StringComparison.Ordinal)
                => "Invalid analysis request",
            _ => "Analysis request failed",
        };
    }

    /// <summary>
    /// Builds the problem for a request-parse failure: status and primary code from
    /// <see cref="PipelineRequestProblemMapper"/> plus the complete deterministic finding list in
    /// the <c>errors</c> extension.
    /// </summary>
    public static ProblemDetails ForRequestFindings(
        IReadOnlyList<PipelineRequestValidationError> findings,
        HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(findings);
        ArgumentNullException.ThrowIfNull(context);

        var problem = PipelineRequestProblemMapper.Map(findings);
        var details = Create(problem.Code, problem.Detail, problem.Status, context);

        details.Extensions["errors"] = findings
            .Select(finding => new PipelineRequestErrorEntry
            {
                Code = finding.Code,
                Path = finding.FieldPath,
                Message = finding.Message,
            })
            .ToArray();

        return details;
    }
}
