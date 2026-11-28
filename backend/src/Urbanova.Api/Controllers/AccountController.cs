using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Urbanova.Api.Swagger;
using Urbanova.Api.Validation;
using Urbanova.Application.Auth;
using Urbanova.Application.Organizations;

namespace Urbanova.Api.Controllers;

/// <summary>
/// Authenticated account management: password changes and active session control.
/// Endpoints are mapped under api/auth to align with the client contract.
/// </summary>
[ApiController]
[Route("api/auth")]
[Authorize]
[Produces("application/json")]
public sealed class AccountController(IAuthService auth) : ControllerBase
{
    [HttpPost("change-password")]
    [TypeFilter(typeof(AuthValidationEnvelopeFilter))]
    [ProducesResponseType(typeof(ChangePasswordResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(AuthValidationProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<ChangePasswordResponse>> ChangePassword(
        [FromBody] ChangePasswordRequest request,
        [FromServices] IValidator<ChangePasswordRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return ValidationFailure(validation);

        var sub = User.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(sub, out var userId))
            return Unauthorized();

        try
        {
            await auth.ChangePasswordAsync(userId, request, ct);
            return Ok(new ChangePasswordResponse("Password updated successfully."));
        }
        catch (AuthValidationException ex)
        {
            return ValidationFailure(ex);
        }
        catch (AuthException ex)
        {
            return BadRequest(Problem(ex.ErrorCode, ex.Message, StatusCodes.Status400BadRequest));
        }
    }

    [HttpPost("logout")]
    [ProducesResponseType(typeof(SessionActionResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<SessionActionResponse>> Logout(CancellationToken ct)
    {
        var sub = User.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(sub, out var userId))
            return Unauthorized();

        await auth.LogoutAsync(userId, CurrentSessionId(), ct);
        return Ok(new SessionActionResponse("Signed out successfully."));
    }

    [HttpGet("sessions")]
    [ProducesResponseType(typeof(IReadOnlyList<UserSessionResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<UserSessionResponse>>> GetActiveSessions(CancellationToken ct)
    {
        var sub = User.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(sub, out var userId))
            return Unauthorized();

        return Ok(await auth.GetActiveSessionsAsync(userId, CurrentSessionId(), ct));
    }

    [HttpPost("sessions/{id:guid}/revoke")]
    [ProducesResponseType(typeof(SessionActionResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<SessionActionResponse>> TerminateSession(Guid id, CancellationToken ct)
    {
        var sub = User.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(sub, out var userId))
            return Unauthorized();

        await auth.TerminateSessionAsync(userId, id, ct);
        return Ok(new SessionActionResponse("Session revoked successfully."));
    }

    [HttpPost("sessions/revoke-others")]
    [ProducesResponseType(typeof(SessionActionResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<SessionActionResponse>> TerminateOtherSessions(CancellationToken ct)
    {
        var sub = User.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(sub, out var userId))
            return Unauthorized();

        await auth.TerminateOtherSessionsAsync(userId, CurrentSessionId(), ct);
        return Ok(new SessionActionResponse("All other sessions revoked successfully."));
    }

    /// <summary>The access token's sid claim, or null for a legacy token without one.</summary>
    private Guid? CurrentSessionId() =>
        Guid.TryParse(User.FindFirstValue(AuthClaimTypes.SessionId) ?? User.FindFirstValue(ClaimTypes.Sid), out var sessionId)
            ? sessionId
            : null;

    private JsonResult ValidationFailure(FluentValidation.Results.ValidationResult validation) =>
        AuthValidationProblemFactory.Create(
            HttpContext,
            validation.Errors
                .GroupBy(e => e.PropertyName)
                .Select(g => new KeyValuePair<string, string[]>(
                    g.Key,
                    g.Select(e => e.ErrorMessage).ToArray())));

    private JsonResult ValidationFailure(AuthValidationException exception) =>
        AuthValidationProblemFactory.Create(HttpContext, exception.Errors);

    private ProblemDetails Problem(string code, string detail, int status) => new()
    {
        Type = $"https://urbanova.local/errors/{code.ToLowerInvariant()}",
        Title = code,
        Status = status,
        Detail = detail,
        Instance = Request.Path,
        Extensions = { ["traceId"] = HttpContext.TraceIdentifier, ["code"] = code },
    };
}
