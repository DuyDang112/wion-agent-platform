using FluentValidation;
using WionAgent.ControlPlane.Governance.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class SetRoleRequestValidator : AbstractValidator<SetProjectRole>
{
    public SetRoleRequestValidator()
    {
        RuleFor(request => request.Name).Must(GovernanceRules.ValidName);
        RuleFor(request => request.Permissions).Must(GovernanceRules.ValidPermissions);
    }
}
