using FluentValidation;
using WionAgent.ControlPlane.Governance.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class SetOrgMonthlyBudgetRequestValidator : AbstractValidator<MonthlyBudgetLimit>
{
    public SetOrgMonthlyBudgetRequestValidator()
    {
        RuleFor(request => request.ExpectedRevision).Must(revision => GovernanceRules.ValidRevision(revision, true));
    }
}
