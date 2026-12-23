using FluentValidation;
using WionAgent.ControlPlane.Governance.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class SetOrgBudgetRequestValidator : AbstractValidator<BudgetLimitRequest>
{
    public SetOrgBudgetRequestValidator()
    {
        RuleFor(request => request.LimitUsd).Must(BudgetPolicy.ValidAmount);
        RuleFor(request => request.ExpectedLimitUsd).Must(BudgetPolicy.ValidAmount);
    }
}
