using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Urbanova.Api.Integration;

namespace Urbanova.Api.Controllers;

[ApiController]
[Route("api/detective")]
[Authorize]
[Produces("application/json")]
[QuarantinedSurface(IntegrationSurfaces.Detective)]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class DetectiveController(
    IHttpClientFactory httpClientFactory,
    IConfiguration config) : ControllerBase
{
    private string GetEngineUrl()
    {
        var url = config["AiEngine:BaseUrl"];
        if (string.IsNullOrWhiteSpace(url))
            throw new InvalidOperationException(
                "AiEngine:BaseUrl is not configured. The Detective proxy is quarantined and has no default endpoint.");
        return url.TrimEnd('/');
    }

    [HttpGet("catalog")]
    public async Task<IActionResult> GetCatalog(CancellationToken ct)
    {
        var client = httpClientFactory.CreateClient();
        try
        {
            var res = await client.GetAsync($"{GetEngineUrl()}/api/v1/detective/catalog", ct);
            var content = await res.Content.ReadAsStringAsync(ct);
            return Content(content, "application/json");
        }
        catch (Exception)
        {
            return StatusCode(503, new { error = "AI & NASA Engine is unreachable", detail = "The AI engine could not be reached." });
        }
    }

    [HttpPost("trend")]
    public async Task<IActionResult> GetTrend([FromBody] JsonElement body, CancellationToken ct)
    {
        var client = httpClientFactory.CreateClient();
        try
        {
            using var httpContent = new StringContent(body.GetRawText(), Encoding.UTF8, "application/json");
            var res = await client.PostAsync($"{GetEngineUrl()}/api/v1/detective/trend", httpContent, ct);
            var content = await res.Content.ReadAsStringAsync(ct);
            return Content(content, "application/json");
        }
        catch (Exception)
        {
            return StatusCode(503, new { error = "AI & NASA Engine is unreachable", detail = "The AI engine could not be reached." });
        }
    }

    [HttpPost("map")]
    public async Task<IActionResult> GetTrendMap([FromBody] JsonElement body, CancellationToken ct)
    {
        var client = httpClientFactory.CreateClient();
        try
        {
            using var httpContent = new StringContent(body.GetRawText(), Encoding.UTF8, "application/json");
            var res = await client.PostAsync($"{GetEngineUrl()}/api/v1/detective/map", httpContent, ct);
            var content = await res.Content.ReadAsStringAsync(ct);
            return Content(content, "application/json");
        }
        catch (Exception)
        {
            return StatusCode(503, new { error = "AI & NASA Engine is unreachable", detail = "The AI engine could not be reached." });
        }
    }

    [HttpGet("validation")]
    public async Task<IActionResult> GetValidation(CancellationToken ct)
    {
        var client = httpClientFactory.CreateClient();
        try
        {
            var res = await client.GetAsync($"{GetEngineUrl()}/api/v1/detective/validation", ct);
            var content = await res.Content.ReadAsStringAsync(ct);
            return Content(content, "application/json");
        }
        catch (Exception)
        {
            return StatusCode(503, new { error = "AI & NASA Engine is unreachable", detail = "The AI engine could not be reached." });
        }
    }
}
