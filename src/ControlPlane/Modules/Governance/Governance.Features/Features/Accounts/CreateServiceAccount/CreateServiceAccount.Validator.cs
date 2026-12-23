using FluentValidation;
using WionAgent.ControlPlane.Governance.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class CreateServiceAccountRequestValidator : AbstractValidator<CreateServiceAccount>
{
    public CreateServiceAccountRequestValidator()
    {
        RuleFor(request => request.Id).NotEmpty();
        RuleFor(request => request.RoleId).NotEmpty();
        RuleFor(request => request.Name).Must(GovernanceRules.ValidName);
        RuleFor(request => request.LifetimeDays).Must(GovernanceRules.ValidCredentialLifetime);
    }
}
