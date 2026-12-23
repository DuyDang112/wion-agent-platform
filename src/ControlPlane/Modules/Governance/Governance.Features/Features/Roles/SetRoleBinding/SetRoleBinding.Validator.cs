using FluentValidation;
using WionAgent.ControlPlane.Governance.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class SetRoleBindingRequestValidator : AbstractValidator<RoleBinding>
{
    public SetRoleBindingRequestValidator()
    {
        RuleFor(request => request.Subject).Must(GovernanceRules.ValidHuman);
    }
}
