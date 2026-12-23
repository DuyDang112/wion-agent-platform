using FluentValidation;
using WionAgent.ControlPlane.Governance.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class SetMcpToolPermissionRequestValidator : AbstractValidator<SetMcpPermission>
{
    public SetMcpToolPermissionRequestValidator()
    {
        RuleFor(request => request.ExpectedRevision).Must(revision => GovernanceRules.ValidRevision(revision, true));
    }
}
