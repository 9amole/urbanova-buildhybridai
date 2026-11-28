using FluentValidation;
using Urbanova.Domain;

namespace Urbanova.Application.Organizations;

public sealed class CreateOrganizationRequestValidator : AbstractValidator<CreateOrganizationRequest>
{
    public CreateOrganizationRequestValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Organization name is required.")
            .MaximumLength(200).WithMessage("Organization name must not exceed 200 characters.");

        RuleFor(x => x.SubscriptionPlan)
            .IsInEnum().WithMessage("A valid subscription plan must be specified.")
            .Must(plan => plan is SubscriptionPlan.Business or SubscriptionPlan.Enterprise)
            .WithMessage("Organizations use the Business or Enterprise subscription plan.");
    }
}

public sealed class UpdateOrganizationPlanRequestValidator : AbstractValidator<UpdateOrganizationPlanRequest>
{
    public UpdateOrganizationPlanRequestValidator()
    {
        RuleFor(x => x.SubscriptionPlan)
            .IsInEnum().WithMessage("A valid subscription plan must be specified.")
            .Must(plan => plan is SubscriptionPlan.Business or SubscriptionPlan.Enterprise)
            .WithMessage("Organizations use the Business or Enterprise subscription plan.");
    }
}

public sealed class CreateInvitationRequestValidator : AbstractValidator<CreateInvitationRequest>
{
    public CreateInvitationRequestValidator()
    {
        RuleFor(x => x.Email)
            .NotEmpty().WithMessage("Email is required.")
            .EmailAddress().WithMessage("A valid email address is required.")
            .MaximumLength(256).WithMessage("Email must not exceed 256 characters.");

        RuleFor(x => x.Role)
            .IsInEnum().WithMessage("A valid organization role must be specified.")
            .Must(r => r != OrganizationRole.Owner)
            .WithMessage("Invitations cannot directly grant the Owner role.");
    }
}

public sealed class AcceptInvitationRequestValidator : AbstractValidator<AcceptInvitationRequest>
{
    public AcceptInvitationRequestValidator()
    {
        RuleFor(x => x.Token)
            .NotEmpty().WithMessage("Invitation token is required.")
            .MaximumLength(512).WithMessage("Invitation token is invalid.");
    }
}

public sealed class UpdateMemberRoleRequestValidator : AbstractValidator<UpdateMemberRoleRequest>
{
    public UpdateMemberRoleRequestValidator()
    {
        RuleFor(x => x.Role)
            .IsInEnum().WithMessage("A valid organization role must be specified.")
            .Must(r => r != OrganizationRole.Owner)
            .WithMessage("Cannot promote to Owner directly; ownership transfer must be used.");
    }
}

public sealed class TransferOwnershipRequestValidator : AbstractValidator<TransferOwnershipRequest>
{
    public TransferOwnershipRequestValidator()
    {
        RuleFor(x => x.NewOwnerId)
            .NotEmpty().WithMessage("New owner identifier is required.");
    }
}

public sealed class AssignProjectMemberRequestValidator : AbstractValidator<AssignProjectMemberRequest>
{
    public AssignProjectMemberRequestValidator()
    {
        RuleFor(x => x.UserId)
            .NotEmpty().WithMessage("User identifier is required.");

        RuleFor(x => x.Role)
            .IsInEnum().WithMessage("A valid project role must be specified.");
    }
}
