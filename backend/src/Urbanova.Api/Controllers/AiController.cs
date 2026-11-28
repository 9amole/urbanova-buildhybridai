using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Urbanova.Api.Integration;
using Urbanova.Application.Common;

namespace Urbanova.Api.Controllers;

[ApiController]
[Route("api/ai")]
[Authorize]
[Produces("application/json")]
[QuarantinedSurface(IntegrationSurfaces.RawAiProxy)]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class AiController(
    IHttpClientFactory httpClientFactory,
    IConfiguration config,
    ICurrentUserService me) : ControllerBase
{
    private string GetEngineUrl()
    {
        var url = config["AiEngine:BaseUrl"];
        if (string.IsNullOrWhiteSpace(url))
            throw new InvalidOperationException(
                "AiEngine:BaseUrl is not configured. The raw AI proxy is quarantined and has no default endpoint.");
        return url.TrimEnd('/');
    }

    [HttpGet("meta")]
    public async Task<IActionResult> GetMeta(CancellationToken ct)
    {
        var client = httpClientFactory.CreateClient();
        try
        {
            var res = await client.GetAsync($"{GetEngineUrl()}/api/v1/meta", ct);
            var content = await res.Content.ReadAsStringAsync(ct);
            return Content(content, "application/json");
        }
        catch (Exception)
        {
            return StatusCode(503, new { error = "AI Engine is unreachable", detail = "The AI engine could not be reached." });
        }
    }

    [HttpPost("analysis-runs/{runId}/insights")]
    public async Task<IActionResult> MakeInsights(string runId, [FromBody] JsonElement? body, CancellationToken ct)
    {
        var client = httpClientFactory.CreateClient();
        try
        {
            var rawJson = body?.GetRawText() ?? "{}";
            using var httpContent = new StringContent(rawJson, Encoding.UTF8, "application/json");
            var res = await client.PostAsync($"{GetEngineUrl()}/api/v1/analysis-runs/{runId}/insights", httpContent, ct);
            var content = await res.Content.ReadAsStringAsync(ct);
            return Content(content, "application/json");
        }
        catch (Exception)
        {
            return StatusCode(503, new { error = "AI Engine is unreachable", detail = "The AI engine could not be reached." });
        }
    }

    [HttpPost("analysis-runs/{runId}/ask")]
    public async Task<IActionResult> Ask(string runId, [FromBody] JsonElement body, CancellationToken ct)
    {
        var client = httpClientFactory.CreateClient();
        try
        {
            using var httpContent = new StringContent(body.GetRawText(), Encoding.UTF8, "application/json");
            var res = await client.PostAsync($"{GetEngineUrl()}/api/v1/analysis-runs/{runId}/ask", httpContent, ct);
            var content = await res.Content.ReadAsStringAsync(ct);
            return Content(content, "application/json");
        }
        catch (Exception)
        {
            return StatusCode(503, new { error = "AI Engine is unreachable", detail = "The AI engine could not be reached." });
        }
    }

    [HttpPost("analysis-runs/{runId}/chat")]
    public async Task<IActionResult> PostChat(string runId, [FromBody] JsonElement body, CancellationToken ct)
    {
        var client = httpClientFactory.CreateClient();
        try
        {
            using var httpContent = new StringContent(body.GetRawText(), Encoding.UTF8, "application/json");
            var res = await client.PostAsync($"{GetEngineUrl()}/api/v1/analysis-runs/{runId}/chat", httpContent, ct);
            var content = await res.Content.ReadAsStringAsync(ct);
            return Content(content, "application/json");
        }
        catch (Exception)
        {
            return StatusCode(503, new { error = "AI Engine is unreachable", detail = "The AI engine could not be reached." });
        }
    }
}
