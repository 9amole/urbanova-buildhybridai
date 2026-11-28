using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Urbanova.Application.Common;
using Urbanova.Application.Companies;

namespace Urbanova.Api.Controllers;

/// <summary>
/// User directory: every user with the company they work for (if any).
/// Authenticated callers only; emails are visible to all members by design.
/// </summary>
[ApiController]
[Route("api/users")]
[Authorize]
[Produces("application/json")]
public sealed class UsersController(IUserService users) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(DirectoryUserResponse[]), StatusCodes.Status200OK)]
    public async Task<ActionResult> List(CancellationToken ct) =>
        Ok(await users.ListAsync(ct));

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(DirectoryUserResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<DirectoryUserResponse>> GetById(Guid id, CancellationToken ct)
    {
        try
        {
            return Ok(await users.GetAsync(id, ct));
        }
        catch (CompanyException ex)
        {
            return NotFound(Problem(ex.ErrorCode, ex.Message, StatusCodes.Status404NotFound));
        }
    }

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
