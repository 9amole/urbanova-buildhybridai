using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.Api.Controllers;

/// <summary>
/// User settings and preferences API for the Urbanova dashboard.
/// Persists preferences, notifications, and profile across sessions.
/// </summary>
[ApiController]
[Route("api/settings")]
[Authorize]
[Produces("application/json")]
public sealed class SettingsController(
    AppDbContext db,
    UserManager<UrbanovaIdentityUser> userManager) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult> GetSettings(CancellationToken ct)
    {
        var sub = User.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(sub, out var userId))
            return Unauthorized();

        var settings = await db.UserSettings
            .AsNoTracking()
            .SingleOrDefaultAsync(s => s.UserId == userId, ct);

        var domainUser = await db.DomainUsers
            .Include(u => u.Company)
            .AsNoTracking()
            .SingleOrDefaultAsync(u => u.Id == userId, ct);

        var identityUser = await userManager.FindByIdAsync(userId.ToString());

        var preferences = !string.IsNullOrWhiteSpace(settings?.PreferencesJson)
            ? JsonSerializer.Deserialize<JsonElement>(settings.PreferencesJson, JsonOptions)
            : JsonSerializer.SerializeToElement(new
            {
                language = "en",
                units = "metric",
                theme = "light",
                timezone = "UTC",
                dateFormat = "DD/MM/YYYY",
                updatedAt = (string?)null
            }, JsonOptions);

        var notifications = !string.IsNullOrWhiteSpace(settings?.NotificationsJson)
            ? JsonSerializer.Deserialize<JsonElement>(settings.NotificationsJson, JsonOptions)
            : JsonSerializer.SerializeToElement(new
            {
                email = true,
                analysisComplete = true,
                reportReady = true,
                weekly = true,
                product = true,
                updatedAt = (string?)null
            }, JsonOptions);

        // Saved extra profile fields (gender, recoveryEmail, photo)
        JsonElement? extraProfile = null;
        if (!string.IsNullOrWhiteSpace(settings?.ProfileJson))
        {
            try { extraProfile = JsonSerializer.Deserialize<JsonElement>(settings.ProfileJson, JsonOptions); }
            catch { /* fallback */ }
        }

        string? gender = null;
        string? recoveryEmail = null;
        string? photo = null;

        if (extraProfile.HasValue && extraProfile.Value.ValueKind == JsonValueKind.Object)
        {
            if (extraProfile.Value.TryGetProperty("gender", out var g) && g.ValueKind == JsonValueKind.String)
                gender = g.GetString();
            if (extraProfile.Value.TryGetProperty("recoveryEmail", out var re) && re.ValueKind == JsonValueKind.String)
                recoveryEmail = re.GetString();
            if (extraProfile.Value.TryGetProperty("photo", out var p) && p.ValueKind == JsonValueKind.String)
                photo = p.GetString();
        }

        var profile = new
        {
            fullName = domainUser?.DisplayName ?? identityUser?.DisplayName ?? string.Empty,
            email = domainUser?.Email ?? identityUser?.Email ?? string.Empty,
            role = domainUser?.Role ?? string.Empty,
            company = domainUser?.Company?.Name ?? string.Empty,
            phone = identityUser?.PhoneNumber ?? string.Empty,
            workspace = domainUser?.Company?.Name ?? string.Empty,
            gender = gender ?? string.Empty,
            recoveryEmail = recoveryEmail ?? string.Empty,
            photo,
            updatedAt = settings?.UpdatedAt.ToString("O")
        };

        return Ok(new
        {
            profile,
            preferences,
            notifications
        });
    }

    [HttpPut("{section}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult> SaveSection(
        string section,
        [FromBody] JsonElement payload,
        CancellationToken ct)
    {
        var sub = User.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(sub, out var userId))
            return Unauthorized();

        var normalizedSection = section.ToLowerInvariant();
        var rawJson = payload.GetRawText();

        var settings = await db.UserSettings
            .SingleOrDefaultAsync(s => s.UserId == userId, ct);

        if (settings is null)
        {
            settings = new UserSettings { UserId = userId };
            db.UserSettings.Add(settings);
        }

        switch (normalizedSection)
        {
            case "preferences":
                settings.PreferencesJson = rawJson;
                break;

            case "notifications":
                settings.NotificationsJson = rawJson;
                break;

            case "profile":
                settings.ProfileJson = rawJson;
                // Also propagate changes to domain user and identity user
                if (payload.ValueKind == JsonValueKind.Object)
                {
                    var domainUser = await db.DomainUsers.SingleOrDefaultAsync(u => u.Id == userId, ct);
                    var identityUser = await userManager.FindByIdAsync(userId.ToString());

                    if (payload.TryGetProperty("fullName", out var fn) && fn.ValueKind == JsonValueKind.String)
                    {
                        var name = fn.GetString();
                        if (!string.IsNullOrWhiteSpace(name))
                        {
                            if (domainUser is not null) domainUser.DisplayName = name;
                            if (identityUser is not null) identityUser.DisplayName = name;
                        }
                    }

                    if (payload.TryGetProperty("role", out var r) && r.ValueKind == JsonValueKind.String)
                    {
                        if (domainUser is not null) domainUser.Role = r.GetString();
                    }

                    if (payload.TryGetProperty("phone", out var ph) && ph.ValueKind == JsonValueKind.String)
                    {
                        if (identityUser is not null) identityUser.PhoneNumber = ph.GetString();
                    }

                    if (identityUser is not null)
                        await userManager.UpdateAsync(identityUser);
                }
                break;

            default:
                // Accept other sections (plan, integrations, etc.) without error
                break;
        }

        await db.SaveChangesAsync(ct);
        return Ok(new { message = $"Settings section '{section}' updated successfully." });
    }
}
