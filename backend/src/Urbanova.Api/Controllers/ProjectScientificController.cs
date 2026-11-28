using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Urbanova.Api.Integration;
using Urbanova.Api.Workflow;
using Urbanova.Application.Common;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.Api.Controllers;

/// <summary>SQL projects are the catalog of record; science is provisioned only after site setup.</summary>
[ApiController]
[Authorize]
[Route("api/projects/{id:guid}/scientific")]
[QuarantinedSurface(IntegrationSurfaces.LegacyWorkflowBridge)]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class ProjectScientificController(AppDbContext db, WorkflowEngineClient engine, ICurrentUserService user) : ControllerBase
{
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> Locks = new();

    [HttpPost("sync")]
    public async Task<IActionResult> Sync(Guid id, CancellationToken ct)
    {
        var gate = Locks.GetOrAdd(user.UserId ?? Guid.Empty, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            // Account mapping belongs to the owner. Never expose an engine account through a shared project.
            var project = await db.Projects.Include(p => p.Site)
                .SingleOrDefaultAsync(p => p.Id == id && p.OwnerId == user.UserId, ct);
            if (project is null) return NotFound();
            var site = project.Site;
            if (site?.Latitude is null || site.Longitude is null)
                return UnprocessableEntity(new { detail = "Save the site latitude and longitude before connecting the analysis service." });
            var marker = $"[urbanova-backend:{project.Id:D}]";
            var warnings = new List<string>();
            var payload = new JsonObject
            {
                ["name"] = project.Name, ["description"] = $"{project.Description}\n{marker}".Trim(),
                ["project_type"] = project.ProjectType, ["country"] = site.Country,
                ["city_or_address"] = site.City ?? site.Address,
                ["objectives"] = ParseObjectives(project.AnalysisObjective), ["synthetic_data"] = project.SyntheticData
            };
            if (project.ScientificProjectId is null)
            {
                // Reconcile a previous remote success if the SQL save or HTTP response was interrupted.
                using var list = await engine.Send(project.OwnerId, "GET", "projects", [], null, ct);
                if (!list.IsSuccessStatusCode) return await Upstream(list, ct);
                var projects = JsonNode.Parse(await list.Content.ReadAsStringAsync(ct))!.AsArray();
                project.ScientificProjectId = projects.FirstOrDefault(p =>
                    p?["description"]?.GetValue<string>().Contains(marker, StringComparison.Ordinal) == true)?["id"]?.GetValue<string>();
                if (project.ScientificProjectId is not null) await db.SaveChangesAsync(ct);
            }
            if (project.ScientificProjectId is null)
            {
                payload["latitude"] = site.Latitude; payload["longitude"] = site.Longitude;
                payload["boundary"] = ParseBoundary(site.BoundaryGeoJson);
                using var created = await Send(project.OwnerId, "POST", "projects", payload, ct);
                if (!created.IsSuccessStatusCode) return await Upstream(created, ct);
                var body = JsonNode.Parse(await created.Content.ReadAsStringAsync(ct))!;
                warnings.AddRange(ReadWarnings(body));
                project.ScientificProjectId = body["project"]!["id"]!.GetValue<string>();
                await db.SaveChangesAsync(ct);
            }
            using var existing = await engine.Send(project.OwnerId, "GET", $"projects/{project.ScientificProjectId}", [], null, ct);
            if (!existing.IsSuccessStatusCode) return await Upstream(existing, ct);
            var current = JsonNode.Parse(await existing.Content.ReadAsStringAsync(ct))!["project"]!;
            var boundary = ParseBoundary(site.BoundaryGeoJson);
            // Sending unchanged coordinates resets location confirmation in the deployed API.
            if (current["latitude"]?.GetValue<double>() != site.Latitude || current["longitude"]?.GetValue<double>() != site.Longitude ||
                !JsonNode.DeepEquals(current["boundary"], boundary))
            {
                payload["latitude"] = site.Latitude; payload["longitude"] = site.Longitude;
                payload["boundary"] = boundary;
            }
            using var updated = await Send(project.OwnerId, "PATCH", $"projects/{project.ScientificProjectId}", payload, ct);
            if (!updated.IsSuccessStatusCode) return await Upstream(updated, ct);
            warnings.AddRange(ReadWarnings(JsonNode.Parse(await updated.Content.ReadAsStringAsync(ct))!));
            return Ok(new { scientificProjectId = project.ScientificProjectId, warnings = warnings.Distinct() });
        }
        catch (HttpRequestException)
        { return StatusCode(503, new { detail = "The analysis service is unavailable. Your project is saved in the database; retry connecting later." }); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        { return StatusCode(504, new { detail = "The analysis service timed out. Your project remains saved; retry connecting." }); }
        catch (DbUpdateConcurrencyException)
        { return Conflict(new { detail = "The project changed while connecting. Reload and retry." }); }
        finally { gate.Release(); }
    }

    internal static JsonNode? ParseBoundary(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var node = JsonNode.Parse(text)!;
        if (node["type"]?.GetValue<string>() == "Feature") return node["geometry"]?.DeepClone();
        if (node["type"]?.GetValue<string>() == "FeatureCollection")
            return node["features"]?.AsArray().FirstOrDefault(f => f?["geometry"]?["type"]?.GetValue<string>() is "Polygon" or "MultiPolygon")?["geometry"]?.DeepClone();
        return node;
    }

    internal static JsonArray ParseObjectives(string? text)
    {
        try { if (JsonNode.Parse(text ?? "null") is JsonArray array) return array; }
        catch (JsonException) { }
        return new JsonArray("main_concerns");
    }

    private static IEnumerable<string> ReadWarnings(JsonNode body) =>
        (body["warnings"] as JsonArray)?.Select(n => n?.GetValue<string>() ?? "") ?? [];

    private Task<HttpResponseMessage> Send(Guid owner, string method, string path, JsonNode payload, CancellationToken ct) =>
        engine.Send(owner, method, path, Encoding.UTF8.GetBytes(payload.ToJsonString()), "application/json", ct);

    private async Task<IActionResult> Upstream(HttpResponseMessage response, CancellationToken ct) =>
        new ContentResult { StatusCode = (int)response.StatusCode, ContentType = "application/json", Content = await response.Content.ReadAsStringAsync(ct) };
}
