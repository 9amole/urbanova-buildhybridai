using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Urbanova.Application.Organizations;

namespace Urbanova.Api.Controllers;

/// <summary>
/// Organization and team management. Owners and organization admins can perform
/// membership and invitation operations. Project-level access is handled separately
/// via project memberships and the IProjectAccessChecker. Caller identity is always
/// derived from the validated JWT — never from request parameters.
/// </summary>
[ApiController]
[Route("api/organizations")]
[Produces("application/json")]
[Authorize]
public sealed class OrganizationsController(
    IOrganizationService organizations,
    IAuditLogService audit) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType(typeof(OrganizationResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<OrganizationResponse>> Create(
        [FromBody] CreateOrganizationRequest request,
        [FromServices] IValidator<CreateOrganizationRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return ValidationProblem(ToProblem(validation));

        var created = await organizations.CreateOrganizationAsync(CallerId(), request, ct);
        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
    }

    [HttpGet("{id:guid}/members")]
    [ProducesResponseType(typeof(OrganizationMemberResponse[]), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> ListMembers([FromRoute] Guid id, CancellationToken ct)
        => Ok(await organizations.ListMembersAsync(id, CallerId(), ct));

    [HttpGet("{id:guid}/invitations")]
    [ProducesResponseType(typeof(OrganizationInvitationResponse[]), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult> ListInvitations([FromRoute] Guid id, CancellationToken ct)
        => Ok(await organizations.ListInvitationsAsync(id, CallerId(), ct));

    [HttpPost("{id:guid}/invitations")]
    [EnableRateLimiting("organization-invitations")]
    [ProducesResponseType(typeof(OrganizationInvitationResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<OrganizationInvitationResponse>> Invite(
        [FromRoute] Guid id,
        [FromBody] CreateInvitationRequest request,
        [FromServices] IValidator<CreateInvitationRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return ValidationProblem(ToProblem(validation));

        var created = await organizations.InviteMemberAsync(id, CallerId(), request, ct);
        return CreatedAtAction(nameof(ListInvitations), new { id }, created);
    }

    [HttpPost("{id:guid}/invitations/{invitationId:guid}/revoke")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RevokeInvitation(
        [FromRoute] Guid id, [FromRoute] Guid invitationId, CancellationToken ct)
    {
        await organizations.CancelInvitationAsync(id, CallerId(), invitationId, ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/invitations/{invitationId:guid}/resend")]
    [EnableRateLimiting("organization-invitations")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ResendInvitation(
        [FromRoute] Guid id, [FromRoute] Guid invitationId, CancellationToken ct)
    {
        await organizations.ResendInvitationAsync(id, CallerId(), invitationId, ct);
        return NoContent();
    }

    // The emailed token lives in the SPA URL fragment and is posted here in the body.
    // Never bind it from a route or query string: those are routinely captured in logs.
    [HttpPost("invitations/accept")]
    [EnableRateLimiting("organization-invitation-accept")]
    [ProducesResponseType(typeof(OrganizationMemberResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<OrganizationMemberResponse>> AcceptInvitation(
        [FromBody] AcceptInvitationRequest request,
        [FromServices] IValidator<AcceptInvitationRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return ValidationProblem(ToProblem(validation));

        var result = await organizations.AcceptInvitationAsync(request.Token, CallerId(), CallerEmail(), ct);
        return Ok(result);
    }

    [HttpPut("{id:guid}/members/{userId:guid}/role")]
    [ProducesResponseType(typeof(OrganizationMemberResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrganizationMemberResponse>> UpdateMemberRole(
        [FromRoute] Guid id,
        [FromRoute] Guid userId,
        [FromBody] UpdateMemberRoleRequest request,
        [FromServices] IValidator<UpdateMemberRoleRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return ValidationProblem(ToProblem(validation));

        var result = await organizations.UpdateMemberRoleAsync(id, CallerId(), userId, request.Role, ct);
        return Ok(result);
    }

    [HttpDelete("{id:guid}/members/{userId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RemoveMember(
        [FromRoute] Guid id, [FromRoute] Guid userId, CancellationToken ct)
    {
        await organizations.RemoveMemberAsync(id, CallerId(), userId, ct);
        return NoContent();
    }

    /// <summary>
    /// Step 1 of the two-step ownership transfer: the current Owner proposes an
    /// active member. The proposed member must accept before roles change.
    /// </summary>
    [HttpPost("{id:guid}/transfer-ownership")]
    [ProducesResponseType(typeof(OwnershipTransferResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OwnershipTransferResponse>> TransferOwnership(
        [FromRoute] Guid id,
        [FromBody] TransferOwnershipRequest request,
        [FromServices] IValidator<TransferOwnershipRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return ValidationProblem(ToProblem(validation));

        var transfer = await organizations.TransferOwnershipAsync(id, CallerId(), request.NewOwnerId, ct);
        return Accepted(transfer);
    }

    /// <summary>Step 2: the proposed new Owner explicitly accepts the transfer.</summary>
    [HttpPost("{id:guid}/transfer-ownership/{transferId:guid}/accept")]
    [ProducesResponseType(typeof(OwnershipTransferResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OwnershipTransferResponse>> AcceptOwnershipTransfer(
        [FromRoute] Guid id, [FromRoute] Guid transferId, CancellationToken ct)
        => Ok(await organizations.AcceptOwnershipTransferAsync(id, CallerId(), transferId, ct));

    [HttpGet("{id:guid}/transfer-ownership/pending")]
    [ProducesResponseType(typeof(OwnershipTransferResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<OwnershipTransferResponse>> GetPendingOwnershipTransfer(
        [FromRoute] Guid id, CancellationToken ct)
    {
        var transfer = await organizations.GetPendingOwnershipTransferAsync(id, CallerId(), ct);
        return transfer is null ? NoContent() : Ok(transfer);
    }

    [HttpPost("{id:guid}/transfer-ownership/{transferId:guid}/cancel")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CancelOwnershipTransfer(
        [FromRoute] Guid id, [FromRoute] Guid transferId, CancellationToken ct)
    {
        await organizations.CancelOwnershipTransferAsync(id, CallerId(), transferId, ct);
        return NoContent();
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> GetById([FromRoute] Guid id, CancellationToken ct)
    {
        var organization = await organizations.GetOrganizationAsync(id, CallerId(), ct);
        var members = await organizations.ListMembersAsync(id, CallerId(), ct);
        return Ok(new
        {
            companyId = organization.Id,
            name = organization.Name,
            status = organization.Status,
            subscriptionPlan = organization.SubscriptionPlan,
            callerRole = organization.CallerRole,
            members,
        });
    }

    [HttpPut("{id:guid}/subscription-plan")]
    [ProducesResponseType(typeof(OrganizationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrganizationResponse>> UpdateSubscriptionPlan(
        [FromRoute] Guid id,
        [FromBody] UpdateOrganizationPlanRequest request,
        [FromServices] IValidator<UpdateOrganizationPlanRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return ValidationProblem(ToProblem(validation));

        return Ok(await organizations.UpdateSubscriptionPlanAsync(id, CallerId(), request, ct));
    }

    [HttpGet("{id:guid}/audit")]
    [ProducesResponseType(typeof(AuditLogResponse[]), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> ListAudit(
        [FromRoute] Guid id,
        [FromQuery] int limit = 50,
        CancellationToken ct = default)
        => Ok(await audit.ListAsync(id, CallerId(), limit, ct));

    private Guid CallerId()
    {
        var sub = User.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(sub, out var userId))
            throw new OrganizationException("INVALID_TOKEN", "Could not identify the caller.", 401);
        return userId;
    }

    private string CallerEmail() =>
        User.FindFirstValue(JwtRegisteredClaimNames.Email)
        ?? User.FindFirstValue(ClaimTypes.Email)
        ?? throw new OrganizationException("INVALID_TOKEN", "The authenticated token has no email claim.", 401);

    private static ValidationProblemDetails ToProblem(FluentValidation.Results.ValidationResult validation) =>
        new(validation.Errors
            .GroupBy(e => e.PropertyName)
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray()));
}
