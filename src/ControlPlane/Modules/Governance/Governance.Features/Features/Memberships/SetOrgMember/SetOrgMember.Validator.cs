using FluentValidation;
using WionAgent.ControlPlane.Governance.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class SetOrgMemberRequestValidator : AbstractValidator<SetMembership>
{
    public SetOrgMemberRequestValidator()
    {
        RuleFor(request => request.Subject).Must(GovernanceRules.ValidHuman);
    }
}
