using FluentValidation;
using Urbanova.Domain;

namespace Urbanova.Application.Platform;

/// <summary>
/// Platform status changes are limited to the two administrative statuses. PendingVerification
/// is derived from the verification flow and Active is re-established by the account owner or
/// support policy, never by re-labelling an account as pending.
/// </summary>
public sealed class UpdateAccountStatusRequestValidator : AbstractValidator<UpdateAccountStatusRequest>
{
    public UpdateAccountStatusRequestValidator()
    {
        RuleFor(x => x.Status)
            .IsInEnum().WithMessage("A valid account status must be specified.")
            .Must(status => status is AccountStatus.Active
                or AccountStatus.Suspended
                or AccountStatus.Deactivated)
            .WithMessage("Account status must be Active, Suspended, or Deactivated.");
    }
}
