using FluentValidation;
using WionAgent.ControlPlane.Governance.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class RotateServiceAccountRequestValidator : AbstractValidator<RotateServiceAccount>
{
    public RotateServiceAccountRequestValidator()
    {
        RuleFor(request => request.ExpectedRevision).Must(revision => GovernanceRules.ValidRevision(revision));
        RuleFor(request => request.LifetimeDays).Must(GovernanceRules.ValidCredentialLifetime);
    }
}
