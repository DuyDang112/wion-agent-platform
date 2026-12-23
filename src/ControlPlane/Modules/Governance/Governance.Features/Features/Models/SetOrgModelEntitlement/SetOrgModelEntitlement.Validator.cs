using FluentValidation;
using WionAgent.ControlPlane.Governance.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class SetOrgModelEntitlementRequestValidator : AbstractValidator<SetModelVersionEnabled>
{
    public SetOrgModelEntitlementRequestValidator()
    {
        RuleFor(request => request.ExpectedRevision).Must(revision => GovernanceRules.ValidRevision(revision, true));
    }
}
