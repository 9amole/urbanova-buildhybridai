using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Urbanova.Application.EngineWorkspaces;
using Urbanova.Infrastructure.Auth.Ownership;

namespace Urbanova.Api.Controllers;

/// <summary>
/// The engine workspace API (docs/ENGINE_WORKSPACE_API.md): <c>/api/projects/{projectId}/engine/...</c>.
/// Authenticated and owner-scoped (<c>MustOwnProject</c>). Errors are ProblemDetails with a <c>code</c> extension
/// (and <c>details</c> with the engine's <c>loc</c> paths for <c>engine_rejected</c>).
/// </summary>
[ApiController]
[Route("api/projects/{projectId:guid}/engine")]
[Authorize]
[Produces("application/json")]
public sealed class EngineWorkspaceController(IEngineWorkspaceService workspace, IAuthorizationService authz) : ControllerBase
{
    private const long MaxUploadRequestBytes = 30L * 1024 * 1024; // 25 MB file + form overhead

    [HttpGet]
    [ProducesResponseType(typeof(EngineWorkspaceState), StatusCodes.Status200OK)]
    public Task<IActionResult> Get(Guid projectId, CancellationToken ct) =>
        Run(projectId, () => workspace.GetAsync(projectId, ct));

    [HttpPost("plan")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxUploadRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadRequestBytes)]
    [ProducesResponseType(typeof(EngineWorkspaceState), StatusCodes.Status200OK)]
    public Task<IActionResult> UploadPlan(
        Guid projectId, IFormFile file, [FromForm] string? epsg, [FromForm] string? design, CancellationToken ct) =>
        Run(projectId, async () =>
        {
            await using var stream = file.OpenReadStream();
            return await workspace.UploadPlanAsync(projectId, Upload(file, stream), epsg, design, ct);
        });

    [HttpPut("designs/{designId}")]
    [ProducesResponseType(typeof(EngineWorkspaceState), StatusCodes.Status200OK)]
    public Task<IActionResult> PutDesign(Guid projectId, string designId, [FromBody] EnginePutDesignRequest body, CancellationToken ct) =>
        Run(projectId, () => workspace.PutDesignAsync(projectId, designId, body.Features, ct));

    [HttpDelete("designs/alternative")]
    [ProducesResponseType(typeof(EngineWorkspaceState), StatusCodes.Status200OK)]
    public Task<IActionResult> DeleteAlternative(Guid projectId, CancellationToken ct) =>
        Run(projectId, () => workspace.DeleteAlternativeAsync(projectId, ct));

    [HttpPost("rules/extract")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxUploadRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadRequestBytes)]
    [ProducesResponseType(typeof(EngineWorkspaceState), StatusCodes.Status200OK)]
    public Task<IActionResult> ExtractRules(Guid projectId, IFormFile file, CancellationToken ct) =>
        Run(projectId, async () =>
        {
            await using var stream = file.OpenReadStream();
            return await workspace.ExtractRulesAsync(projectId, Upload(file, stream), ct);
        });

    [HttpPut("rules")]
    [ProducesResponseType(typeof(EngineWorkspaceState), StatusCodes.Status200OK)]
    public Task<IActionResult> PutRules(Guid projectId, [FromBody] EnginePutRulesRequest body, CancellationToken ct) =>
        Run(projectId, () => workspace.PutRulesAsync(projectId, body.Rules ?? [], ct));

    /// <summary>Synchronous: up to the engine's 14-minute deadline (plus at most 2 retries on 502/503/504).</summary>
    [HttpPost("analyse")]
    [ProducesResponseType(typeof(EngineWorkspaceState), StatusCodes.Status200OK)]
    public Task<IActionResult> Analyse(Guid projectId, [FromBody] EngineAnalyseRequest? body, CancellationToken ct) =>
        Run(projectId, () => workspace.AnalyseAsync(projectId, body?.Objectives, ct));

    [HttpPost("report")]
    [ProducesResponseType(typeof(EngineWorkspaceState), StatusCodes.Status200OK)]
    public Task<IActionResult> Report(Guid projectId, [FromBody] EngineReportRequest? body, CancellationToken ct) =>
        Run(projectId, () => workspace.ReportAsync(projectId, body?.Lang, ct));

    [HttpGet("report/{lang}")]
    [Produces("application/pdf", "application/problem+json")]
    [ProducesResponseType(typeof(FileStreamResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> DownloadReport(Guid projectId, string lang, CancellationToken ct)
    {
        if (!await OwnsAsync(projectId))
        {
            return Forbid();
        }

        try
        {
            var file = await workspace.OpenReportAsync(projectId, lang, ct);
            return File(file.Content, "application/pdf", file.FileName);
        }
        catch (EngineWorkspaceException exception)
        {
            return Problem(exception);
        }
    }

    // ------------------------------------------------------------------ helpers

    private async Task<IActionResult> Run(Guid projectId, Func<Task<EngineWorkspaceState>> action)
    {
        if (!await OwnsAsync(projectId))
        {
            return Forbid();
        }

        try
        {
            return Ok(await action());
        }
        catch (EngineWorkspaceException exception)
        {
            return Problem(exception);
        }
        catch (Exception exception) when (exception is IOException or BadHttpRequestException && !HttpContext.RequestAborted.IsCancellationRequested)
        {
            // The upload could not be read (client went away mid-upload, truncated multipart body).
            return Problem(new EngineWorkspaceException(EngineErrorCodes.EngineRejected, 400, "The uploaded file could not be read.", inner: exception));
        }
    }

    private async Task<bool> OwnsAsync(Guid projectId) =>
        (await authz.AuthorizeAsync(User, projectId, MustOwnProjectHandler.PolicyName)).Succeeded;

    private static EngineUpload Upload(IFormFile file, Stream stream) =>
        new(Path.GetFileName(file.FileName), file.ContentType, stream, file.Length);

    private ObjectResult Problem(EngineWorkspaceException exception)
    {
        var problem = new ProblemDetails
        {
            Type = $"https://urbanova.local/errors/{exception.Code}",
            Title = TitleFor(exception.Code),
            Status = exception.Status,
            Detail = exception.Message,
            Instance = HttpContext.Request.Path,
            Extensions =
            {
                ["traceId"] = HttpContext.TraceIdentifier,
                ["code"] = exception.Code,
            },
        };

        if (exception.Details.Count > 0)
        {
            problem.Extensions["details"] = exception.Details.Select(d => new { loc = d.Loc, msg = d.Msg }).ToList();
        }

        if (exception.EngineCode is not null)
        {
            problem.Extensions["engineCode"] = exception.EngineCode;
        }

        if (exception.RetryAfterSeconds is { } retryAfter)
        {
            Response.Headers.RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture);
            problem.Extensions["retryAfterSeconds"] = retryAfter;
        }

        return new ObjectResult(problem) { StatusCode = exception.Status, ContentTypes = { "application/problem+json" } };
    }

    private static string TitleFor(string code) => code switch
    {
        EngineErrorCodes.EngineUnavailable => "The analysis engine is unavailable",
        EngineErrorCodes.EngineBusy => "The analysis engine is busy",
        EngineErrorCodes.EngineDeadline => "The analysis engine ran out of time",
        EngineErrorCodes.JobRunning => "An analysis is already running",
        EngineErrorCodes.EngineRejected => "The request was rejected",
        EngineErrorCodes.NoDesign => "No baseline design",
        EngineErrorCodes.NoRun => "No analysis run",
        EngineErrorCodes.ReportMismatch => "The report file does not match",
        EngineErrorCodes.NoSite => "The project has no site location",
        EngineErrorCodes.NotFound => "Not found",
        _ => "Engine workspace request failed",
    };
}
