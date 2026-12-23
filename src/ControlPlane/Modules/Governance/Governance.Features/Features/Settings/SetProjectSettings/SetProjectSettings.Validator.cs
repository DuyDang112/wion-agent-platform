using FluentValidation;
using WionAgent.ControlPlane.Governance.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class SetProjectSettingsRequestValidator : AbstractValidator<ProjectSettings>
{
    public SetProjectSettingsRequestValidator()
    {
        RuleFor(request => request.Revision).Must(revision => GovernanceRules.ValidRevision(revision));
    }
}
