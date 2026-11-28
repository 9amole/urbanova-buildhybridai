using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Urbanova.Api.Analysis;
using Urbanova.Application.Analysis;
using Urbanova.Application.AnalysisJobs;
using Urbanova.Application.Common;
using Urbanova.Application.PipelineIntegration;
using Urbanova.Infrastructure.Pipeline;

namespace Urbanova.Api.Controllers;

/// <summary>
/// Public asynchronous scientific-analysis endpoints (BACKEND_API_SPEC.md §1 request contract).
/// <para>
/// <c>POST /api/v1/analysis/run</c> validates the header, bounded body, strict JSON contract,
/// project context and ownership, maps the effective request onto the Python transport contract,
/// canonicalizes and hashes it, then atomically creates or reuses a durable queued job and answers
/// <c>202 Accepted</c> with the job status/result URLs. It never invokes a pipeline, reads or
/// writes files, handles credentials or advances the job beyond <c>queued</c>; a later execution
/// PR owns that work. The status/result endpoints are read-only projections over the persisted
/// job.
/// </para>
/// <para>
/// This controller is separate from the legacy synchronous HeatV01 <c>AnalysisController</c>;
/// the two analysis graphs share no code path. Only the exact routes defined here exist.
/// </para>
/// </summary>
[ApiController]
[Route("api/v1/analysis")]
[Authorize]
public sealed class PipelineAnalysisController(
    IAnalysisJobQueryService jobs,
    IAnalysisJobSubmissionService submissions,
    IAnalysisEntitlementService entitlements,
    ICurrentUserService me,
    IOptions<AiPipelineOptions> aiPipelineOptions) : ControllerBase
{
    private Guid OwnerId() => me.UserId ?? Guid.Empty;

    /// <summary>
    /// Durable submission endpoint. Order (fixed by the contract): authentication (fallback
    /// policy and [Authorize]) → <c>X-Project-Id</c> header → bounded body read (4 MiB) → single
    /// strict parse with one captured UTC instant → request findings (400/413/422) → project
    /// existence (404) → ownership (403) → pure Python request mapping → canonical payload +
    /// hash → atomic create-or-reuse → 202 with <c>Location</c>.
    /// </summary>
    [HttpPost("run")]
    [RequestSizeLimit(PipelineRequestLimits.MaxRequestBodyBytes)]
    [EnableRateLimiting(AnalysisRateLimitPartition.PolicyName)]
    public async Task<IActionResult> Run(CancellationToken cancellationToken)
    {
        var header = ProjectIdHeader.Parse(Request.Headers);

        if (header.Status != ProjectIdHeaderStatus.Valid)
        {
            return header.Status == ProjectIdHeaderStatus.Missing
                ? BadRequestProblem(
                    ProjectIdHeader.RequiredCode,
                    $"The {ProjectIdHeader.HeaderName} header is required.")
                : BadRequestProblem(
                    ProjectIdHeader.InvalidCode,
                    $"The {ProjectIdHeader.HeaderName} header must be exactly one non-empty GUID.");
        }

        using var body = await AnalysisRequestBodyReader.ReadAsync(Request, cancellationToken);

        if (body.IsTooLarge)
        {
            return RequestFindings([PipelineRequestProblemMapper.RequestTooLarge()]);
        }

        // Exactly one clock read for this request: the parser materializes the year/month
        // defaults from this instant and nothing else consults an ambient clock.
        var utcNow = DateTimeOffset.UtcNow;
        var parse = PipelineRequestJson.Parse(body.Utf8Json, utcNow);

        if (!parse.IsValid)
        {
            return RequestFindings(parse.Errors);
        }

        var ownerId = OwnerId();

        try
        {
            await jobs.EnsureProjectOwnedAsync(ownerId, header.ProjectId, cancellationToken);
        }
        catch (AnalysisJobException ex)
        {
            return MapAnalysisJobException(ex);
        }

        try
        {
            // Role authorization succeeded; the plan/quota gate runs separately so a quota
            // failure is never reported as a permission failure (and never grants access).
            await entitlements.EnsureCanRunAnalysisAsync(
                OwnerId(), header.ProjectId, cancellationToken);
        }
        catch (AnalysisEntitlementException ex)
        {
            return AnalysisProblemDetails.Result(AnalysisProblemDetails.Create(
                ex.ErrorCode,
                ex.Message,
                StatusCodes.Status402PaymentRequired,
                HttpContext));
        }

        // Build the internal execution context and map the effective public request onto the
        // exact Python AnalysisRequestSchema body. Mapping is pure and deterministic: it performs
        // no I/O, creates no job, persists nothing and invokes no transport.
        var executionRequest = PipelineAnalysisExecutionRequest.Create(
            header.ProjectId,
            projectName: null,
            parse.EffectiveRequest!,
            aiPipelineOptions.Value);

        var invocation = PipelineRequestMapper.Map(executionRequest);
        var submission = AnalysisJobSubmissionRequest.Create(
            header.ProjectId,
            ownerId,
            invocation,
            aiPipelineOptions.Value.Mode);

        try
        {
            var accepted = await submissions.SubmitAsync(submission, cancellationToken);
            var response = AnalysisJobSubmissionResponse.Create(accepted.JobId, accepted.Status);

            // Relative location of the read-only status projection; the result route is also
            // advertised in the body for clients that poll it directly.
            Response.Headers.Location = response.StatusUrl;

            return StatusCode(StatusCodes.Status202Accepted, response);
        }
        catch (AnalysisJobException ex)
        {
            return MapAnalysisJobException(ex);
        }
    }

    /// <summary>Read-only job status projection (no payload is loaded).</summary>
    [HttpGet("status/{job_id:guid}")]
    public async Task<IActionResult> GetStatus(
        [FromRoute(Name = "job_id")] Guid jobId,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await jobs.GetStatusAsync(OwnerId(), jobId, cancellationToken));
        }
        catch (AnalysisJobException ex)
        {
            return MapAnalysisJobException(ex);
        }
    }

    /// <summary>
    /// Read-only verified result payload: served only after integrity, strict parse, schema and
    /// full contract validation, as the response root (no wrapper).
    /// </summary>
    [HttpGet("result/{job_id:guid}")]
    public async Task<IActionResult> GetResult(
        [FromRoute(Name = "job_id")] Guid jobId,
        CancellationToken cancellationToken)
    {
        try
        {
            var content = await jobs.GetResultAsync(OwnerId(), jobId, cancellationToken);
            return File(content.Utf8Json, "application/json; charset=utf-8");
        }
        catch (AnalysisJobException ex)
        {
            return MapAnalysisJobException(ex);
        }
    }

    private IActionResult RequestFindings(IReadOnlyList<PipelineRequestValidationError> findings)
    {
        var problem = AnalysisProblemDetails.ForRequestFindings(findings, HttpContext);
        return AnalysisProblemDetails.Result(problem);
    }

    private IActionResult BadRequestProblem(string code, string detail) => AnalysisProblemDetails.Result(
        AnalysisProblemDetails.Create(code, detail, StatusCodes.Status400BadRequest, HttpContext));

    /// <summary>
    /// Maps coded query/submission failures to HTTP. The result-integrity family is intentionally
    /// surfaced with its exact stable code (still 500) so operators can distinguish stored-data
    /// failures; anything unrecognized becomes a generic INTERNAL_ERROR without internal detail.
    /// </summary>
    private IActionResult MapAnalysisJobException(AnalysisJobException ex)
    {
        var (status, code, detail) = ex.ErrorCode switch
        {
            AnalysisJobErrorCodes.ProjectNotFound or AnalysisJobErrorCodes.JobNotFound
                => (StatusCodes.Status404NotFound, ex.ErrorCode, ex.Message),
            AnalysisJobErrorCodes.ProjectForbidden or AnalysisJobErrorCodes.JobForbidden
                => (StatusCodes.Status403Forbidden, ex.ErrorCode, ex.Message),
            AnalysisJobErrorCodes.NotReady or AnalysisJobErrorCodes.JobFailed
                => (StatusCodes.Status409Conflict, ex.ErrorCode, ex.Message),
            AnalysisJobErrorCodes.ResultMissing
                or AnalysisJobErrorCodes.ResultIntegrityFailed
                or AnalysisJobErrorCodes.ResultMalformed
                or AnalysisJobErrorCodes.ResultSchemaUnsupported
                or AnalysisJobErrorCodes.ResultInvalid
                => (StatusCodes.Status500InternalServerError, ex.ErrorCode, ex.Message),
            _ => (StatusCodes.Status500InternalServerError, AnalysisJobErrorCodes.InternalError, "An unexpected error occurred."),
        };

        return AnalysisProblemDetails.Result(AnalysisProblemDetails.Create(code, detail, status, HttpContext));
    }
}
