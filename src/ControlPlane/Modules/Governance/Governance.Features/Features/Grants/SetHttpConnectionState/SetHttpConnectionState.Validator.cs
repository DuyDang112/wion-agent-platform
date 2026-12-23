using FluentValidation;
using WionAgent.ControlPlane.Governance.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class SetHttpConnectionStateRequestValidator : AbstractValidator<SetHttpConnectionState>
{
    public SetHttpConnectionStateRequestValidator()
    {
        RuleFor(request => request.ExpectedRevision).Must(revision => GovernanceRules.ValidRevision(revision));
    }
}
