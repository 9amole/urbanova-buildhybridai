using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Urbanova.Application.Common;
using Urbanova.Api.Integration;
using Urbanova.Api.Workflow;

namespace Urbanova.Api.Controllers;

/// <summary>Authenticated gateway to the deployed scientific workflow. Python enforces project roles.</summary>
[ApiController]
[QuarantinedSurface(IntegrationSurfaces.LegacyWorkflowBridge)]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class WorkflowController(WorkflowEngineClient engine, ICurrentUserService user) : ControllerBase
{
    private static readonly HashSet<string> Assets =
        ["index.html", "app.js", "embedded.js", "detective.js", "help.js", "styles.css"];

    [AcceptVerbs("GET", "POST")]
    [Route("api/workflow-public/{**path}")]
    [RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> Public(string? path, CancellationToken ct)
    {
        var allowed = Request.Method == "GET"
            ? path is "meta" or "detective/catalog" or "detective/validation"
            : path is "detective/trend" or "detective/map" or "detective/suggest";
        if (!allowed) return NotFound();
        using var body = new MemoryStream();
        await Request.Body.CopyToAsync(body, ct);
        try
        {
            using var response = await engine.Public(Request.Method, path! + Request.QueryString,
                body.ToArray(), Request.ContentType, ct);
            return await Relay(response, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException)
        { return Unavailable(); }
    }

    [HttpGet("api/workflow-ui/{asset}")]
    public async Task<IActionResult> Asset(string asset, CancellationToken ct)
    {
        if (!Assets.Contains(asset)) return NotFound();
        Response.Headers.CacheControl = "no-store";
        try
        {
            if (asset == "embedded.js")
            {
                using var stream = typeof(WorkflowController).Assembly.GetManifestResourceStream("Urbanova.Api.Workflow.embedded.js")!;
                using var reader = new StreamReader(stream);
                return Content(await reader.ReadToEndAsync(ct), "text/javascript");
            }
            using var response = await engine.Asset(asset, ct);
            if (!response.IsSuccessStatusCode) return await Relay(response, ct);
            var text = await response.Content.ReadAsStringAsync(ct);
            text = WorkflowWebAssets.Adapt(asset, text);
            return Content(text, response.Content.Headers.ContentType?.ToString() ?? "text/plain");
        }
        catch (InvalidOperationException)
        {
            return StatusCode(503, new { detail = "The deployed workflow UI has an unsupported version. Update the backend adapter." });
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException)
        { return Unavailable(); }
    }

    [Authorize]
    [AcceptVerbs("GET", "POST", "PATCH", "PUT", "DELETE")]
    [Route("api/workflow/{**path}")]
    [RequestSizeLimit(30 * 1024 * 1024)]
    [DisableFormValueBinding]
    public async Task<IActionResult> Api(string? path, CancellationToken ct)
    {
        if (user.UserId is null) return Unauthorized();
        if (string.IsNullOrEmpty(path) || path.Contains("..") || path.Contains('\\') || path.StartsWith('/') ||
            (path.StartsWith("auth/", StringComparison.OrdinalIgnoreCase) && path != "auth/me"))
            return BadRequest(new { detail = "Unsupported workflow path." });
        using var body = new MemoryStream();
        await Request.Body.CopyToAsync(body, ct);
        try
        {
            using var response = await engine.Send(user.UserId.Value, Request.Method,
                path + Request.QueryString, body.ToArray(), Request.ContentType, ct);
            return await Relay(response, ct);
        }
        catch (InvalidOperationException ex)
        { return StatusCode(503, new { detail = ex.Message }); }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException)
        { return Unavailable(); }
    }

    private ObjectResult Unavailable() => StatusCode(503, new
    { detail = "The scientific workflow service is unavailable." });

    private async Task<IActionResult> Relay(HttpResponseMessage response, CancellationToken ct)
    {
        Response.StatusCode = (int)response.StatusCode;
        Response.ContentType = response.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
        Response.Headers.CacheControl = "no-store";
        if (response.Content.Headers.ContentDisposition is { } disposition)
            Response.Headers.ContentDisposition = disposition.ToString();
        await response.Content.CopyToAsync(Response.Body, ct);
        return new EmptyResult();
    }
}
