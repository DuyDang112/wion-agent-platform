using FluentValidation;

namespace WionAgent.ControlPlane.Definitions.Features;

public sealed class ListTaskVersionsRequestValidator : AbstractValidator<TaskVersionPage>
{
    public ListTaskVersionsRequestValidator()
    {
        RuleFor(request => request.Limit).InclusiveBetween(1, 100);
        RuleFor(request => request.Offset).InclusiveBetween(0, 10_000);
    }
}
