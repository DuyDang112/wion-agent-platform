using FluentValidation;
using WionAgent.ControlPlane.Governance.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class SetTaskPermissionRequestValidator : AbstractValidator<SetTaskPermission>
{
    public SetTaskPermissionRequestValidator()
    {
        RuleFor(request => request.ExpectedRevision).Must(revision => GovernanceRules.ValidRevision(revision));
    }
}
