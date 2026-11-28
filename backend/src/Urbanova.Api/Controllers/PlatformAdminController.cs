using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Urbanova.Application.Platform;
using Urbanova.Infrastructure.Auth;

namespace Urbanova.Api.Controllers;

/// <summary>
/// Internal operational surface. Authorization requires the explicit PlatformAdmin policy;
/// these endpoints expose organization/account metadata only and never grant project content
/// access. Every operation is audited by the service.
/// </summary>
[ApiController]
[Route("api/platform")]
[Produces("application/json")]
[Authorize(Policy = AuthDependencyInjection.PlatformAdminPolicy)]
public sealed class PlatformAdminController(IPlatformAdminService platform) : ControllerBase
{
    [HttpGet("organizations")]
    [ProducesResponseType(typeof(IReadOnlyList<PlatformOrganizationResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult> ListOrganizations(CancellationToken ct)
    {
        var organizations = await platform.ListOrganizationsAsync(CallerId(), ct);
        return Ok(organizations);
    }

    [HttpPut("accounts/{userId:guid}/status")]
    [ProducesResponseType(typeof(PlatformAccountResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PlatformAccountResponse>> UpdateAccountStatus(
        [FromRoute] Guid userId,
        [FromBody] UpdateAccountStatusRequest request,
        [FromServices] IValidator<UpdateAccountStatusRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return ValidationProblem(new ValidationProblemDetails(
                validation.Errors
                    .GroupBy(e => e.PropertyName)
                    .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray())));

        return Ok(await platform.UpdateAccountStatusAsync(CallerId(), userId, request.Status, ct));
    }

    private Guid CallerId()
    {
        var sub = User.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(sub, out var userId)
            ? userId
            : throw new PlatformAdminException("INVALID_TOKEN", "Could not identify the caller.", 401);
    }
}
