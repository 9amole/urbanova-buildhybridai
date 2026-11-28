using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Urbanova.Application.Common;
using Urbanova.Application.Companies;
using Urbanova.Application.Organizations;
using Urbanova.Domain;

namespace Urbanova.Api.Controllers;

/// <summary>
/// Legacy company directory. Global companies without an Owner keep their historical
/// any-authenticated-user management behavior; Module 1 organizations (OwnerId set) can only
/// be updated by an active Owner/Admin and deleted by the Owner. Organization management lives
/// on <see cref="OrganizationsController"/>.
/// </summary>
[ApiController]
[Route("api/companies")]
[Authorize]
[Produces("application/json")]
public sealed class CompaniesController(
    ICompanyService companies,
    IOrganizationService organizations) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType(typeof(CompanyResponse), StatusCodes.Status201Created)]
    public async Task<ActionResult<CompanyResponse>> Create(
        [FromBody] CreateCompanyRequest request,
        [FromServices] IValidator<CreateCompanyRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return ValidationProblem(Details(validation));
        var created = await companies.CreateAsync(request, ct);
        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
    }

    [HttpGet]
    [ProducesResponseType(typeof(CompanyResponse[]), StatusCodes.Status200OK)]
    public async Task<ActionResult> List(CancellationToken ct) =>
        Ok(await companies.ListAsync(ct));

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(CompanyResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<CompanyResponse>> GetById(Guid id, CancellationToken ct)
    {
        try
        {
            return Ok(await companies.GetAsync(id, ct));
        }
        catch (CompanyException ex)
        {
            return NotFound(Problem(ex.ErrorCode, ex.Message, StatusCodes.Status404NotFound));
        }
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(CompanyResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<CompanyResponse>> Update(
        Guid id,
        [FromBody] UpdateCompanyRequest request,
        [FromServices] IValidator<UpdateCompanyRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return ValidationProblem(Details(validation));

        if (!await CallerMayMutateAsync(id, ownerOnly: false, ct))
            return Forbid();

        try
        {
            return Ok(await companies.UpdateAsync(id, request, ct));
        }
        catch (CompanyException ex)
        {
            return NotFound(Problem(ex.ErrorCode, ex.Message, StatusCodes.Status404NotFound));
        }
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        if (!await CallerMayMutateAsync(id, ownerOnly: true, ct))
            return Forbid();

        try
        {
            await companies.DeleteAsync(id, ct);
            return NoContent();
        }
        catch (CompanyException ex)
        {
            return NotFound(Problem(ex.ErrorCode, ex.Message, StatusCodes.Status404NotFound));
        }
    }

    private static ValidationProblemDetails Details(FluentValidation.Results.ValidationResult validation) => new(
        validation.Errors
            .GroupBy(e => e.PropertyName)
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray()));

    /// <summary>
    /// Organization-owned companies are mutation-guarded: an Owner can update/delete, an
    /// Admin can update, and non-members are rejected. Legacy global companies remain open.
    /// </summary>
    private async Task<bool> CallerMayMutateAsync(
        Guid companyId, bool ownerOnly, CancellationToken ct)
    {
        if (!await organizations.IsOrganizationOwnedAsync(companyId, ct))
            return true;

        var sub = User.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(sub, out var callerId))
            return false;

        var role = await organizations.GetCallerRoleAsync(companyId, callerId, ct);
        if (role is null)
            return false;

        return ownerOnly ? role == OrganizationRole.Owner : true;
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
