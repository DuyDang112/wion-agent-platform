using FluentValidation;
using WionAgent.ControlPlane.Governance.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class CreateProjectRequestValidator : AbstractValidator<CreateProject>
{
    public CreateProjectRequestValidator()
    {
        RuleFor(request => request.Id).NotEmpty();
        RuleFor(request => request.Name).Must(GovernanceRules.ValidName);
        RuleFor(request => request.BudgetUsd).Must(BudgetPolicy.ValidAmount);
    }
}
