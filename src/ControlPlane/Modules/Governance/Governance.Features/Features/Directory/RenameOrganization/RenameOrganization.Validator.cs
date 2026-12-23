using FluentValidation;
using WionAgent.ControlPlane.Governance.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class RenameOrganizationRequestValidator : AbstractValidator<RenameDirectoryEntry>
{
    public RenameOrganizationRequestValidator()
    {
        RuleFor(request => request.Name).Must(GovernanceRules.ValidName);
        RuleFor(request => request.ExpectedName).Must(GovernanceRules.ValidName);
    }
}
