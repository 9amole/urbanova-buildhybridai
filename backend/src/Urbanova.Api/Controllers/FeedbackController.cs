using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Urbanova.Application.Common;
using Urbanova.Application.Feedback;

namespace Urbanova.Api.Controllers;

/// <summary>
/// Module 10: User Feedback &amp; Learning.
/// Manages user feedback submission, lifecycle transitions, review histories,
/// descriptive summary analytics, and future evaluation approvals.
/// </summary>
[ApiController]
[Route("api")]
[Authorize]
[Produces("application/json")]
public sealed class FeedbackController(
    IFeedbackService feedbackService,
    IFeedbackAnalyticsService analyticsService,
    ICurrentUserService me) : ControllerBase
{
    private Guid? CallerId => me.UserId;

    [HttpPost("projects/{projectId:guid}/feedback")]
    [ProducesResponseType(typeof(FeedbackSubmissionResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<FeedbackSubmissionResponse>> SubmitFeedback(
        Guid projectId,
        [FromBody] SubmitFeedbackRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        CancellationToken ct)
    {
        if (CallerId is null)
            return Unauthorized(ProblemDetail("UNAUTHORIZED", "Authentication required.", StatusCodes.Status401Unauthorized));

        try
        {
            var result = await feedbackService.SubmitFeedbackAsync(
                CallerId.Value,
                projectId,
                request,
                idempotencyKey,
                ct);

            return CreatedAtAction(
                nameof(GetFeedbackById),
                new { id = result.Id },
                result);
        }
        catch (FeedbackException ex)
        {
            return MapException(ex);
        }
    }

    [HttpGet("projects/{projectId:guid}/feedback")]
    [ProducesResponseType(typeof(PagedFeedbackResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PagedFeedbackResult>> ListProjectFeedback(
        Guid projectId,
        [FromQuery] FeedbackFilterRequest request,
        CancellationToken ct)
    {
        if (CallerId is null)
            return Unauthorized(ProblemDetail("UNAUTHORIZED", "Authentication required.", StatusCodes.Status401Unauthorized));

        try
        {
            var result = await feedbackService.ListProjectFeedbackAsync(
                CallerId.Value,
                projectId,
                request,
                ct);

            return Ok(result);
        }
        catch (FeedbackException ex)
        {
            return MapException(ex);
        }
    }

    [HttpGet("feedback/{id:guid}")]
    [ProducesResponseType(typeof(FeedbackDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<FeedbackDetailResponse>> GetFeedbackById(
        Guid id,
        CancellationToken ct)
    {
        if (CallerId is null)
            return Unauthorized(ProblemDetail("UNAUTHORIZED", "Authentication required.", StatusCodes.Status401Unauthorized));

        try
        {
            var result = await feedbackService.GetFeedbackByIdAsync(
                CallerId.Value,
                id,
                ct);

            return Ok(result);
        }
        catch (FeedbackException ex)
        {
            return MapException(ex);
        }
    }

    [HttpPatch("feedback/{id:guid}/status")]
    [ProducesResponseType(typeof(FeedbackDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<FeedbackDetailResponse>> UpdateFeedbackStatus(
        Guid id,
        [FromBody] UpdateFeedbackStatusRequest request,
        CancellationToken ct)
    {
        if (CallerId is null)
            return Unauthorized(ProblemDetail("UNAUTHORIZED", "Authentication required.", StatusCodes.Status401Unauthorized));

        try
        {
            var result = await feedbackService.UpdateFeedbackStatusAsync(
                CallerId.Value,
                id,
                request,
                ct);

            return Ok(result);
        }
        catch (FeedbackException ex)
        {
            return MapException(ex);
        }
    }

    [HttpPost("feedback/{id:guid}/evaluation-approval")]
    [ProducesResponseType(typeof(FeedbackDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<FeedbackDetailResponse>> ApproveForEvaluation(
        Guid id,
        [FromBody] ApproveFeedbackEvaluationRequest request,
        CancellationToken ct)
    {
        if (CallerId is null)
            return Unauthorized(ProblemDetail("UNAUTHORIZED", "Authentication required.", StatusCodes.Status401Unauthorized));

        try
        {
            var result = await feedbackService.ApproveForEvaluationAsync(
                CallerId.Value,
                id,
                request,
                ct);

            return Ok(result);
        }
        catch (FeedbackException ex)
        {
            return MapException(ex);
        }
    }

    [HttpDelete("feedback/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteFeedback(
        Guid id,
        CancellationToken ct)
    {
        if (CallerId is null)
            return Unauthorized(ProblemDetail("UNAUTHORIZED", "Authentication required.", StatusCodes.Status401Unauthorized));

        try
        {
            await feedbackService.DeleteFeedbackAsync(CallerId.Value, id, ct);
            return NoContent();
        }
        catch (FeedbackException ex)
        {
            return MapException(ex);
        }
    }

    [HttpGet("projects/{projectId:guid}/feedback/summary")]
    [ProducesResponseType(typeof(FeedbackSummaryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<FeedbackSummaryResponse>> GetProjectSummary(
        Guid projectId,
        CancellationToken ct)
    {
        if (CallerId is null)
            return Unauthorized(ProblemDetail("UNAUTHORIZED", "Authentication required.", StatusCodes.Status401Unauthorized));

        try
        {
            var result = await analyticsService.GetProjectSummaryAsync(
                CallerId.Value,
                projectId,
                ct);

            return Ok(result);
        }
        catch (FeedbackException ex)
        {
            return MapException(ex);
        }
    }

    [HttpGet("organizations/{id:guid}/feedback/summary")]
    [ProducesResponseType(typeof(FeedbackSummaryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<FeedbackSummaryResponse>> GetOrganizationSummary(
        Guid id,
        CancellationToken ct)
    {
        if (CallerId is null)
            return Unauthorized(ProblemDetail("UNAUTHORIZED", "Authentication required.", StatusCodes.Status401Unauthorized));

        try
        {
            var result = await analyticsService.GetOrganizationSummaryAsync(
                CallerId.Value,
                id,
                ct);

            return Ok(result);
        }
        catch (FeedbackException ex)
        {
            return MapException(ex);
        }
    }

    private ActionResult MapException(FeedbackException ex) => ex.StatusCode switch
    {
        404 => NotFound(ProblemDetail(ex.Code, ex.Message, 404)),
        403 => StatusCode(StatusCodes.Status403Forbidden, ProblemDetail(ex.Code, ex.Message, 403)),
        409 => Conflict(ProblemDetail(ex.Code, ex.Message, 409)),
        _ => BadRequest(ProblemDetail(ex.Code, ex.Message, ex.StatusCode))
    };

    private ProblemDetails ProblemDetail(string code, string detail, int status) => new()
    {
        Type = $"https://urbanova.local/errors/{code.ToLowerInvariant()}",
        Title = code,
        Status = status,
        Detail = detail,
        Instance = Request.Path,
        Extensions = { ["traceId"] = HttpContext.TraceIdentifier, ["code"] = code }
    };
}
