using FluentValidation;

namespace WionAgent.ControlPlane.Definitions.Features;

public sealed class ListDraftsRequestValidator : AbstractValidator<ListDraftsRequest>
{
    public ListDraftsRequestValidator()
    {
        RuleFor(request => request.Kind).Must(kind => kind is null or "workflow" or "agent" or "task");
        RuleFor(request => request.Offset).InclusiveBetween(0, 10_000);
        RuleFor(request => request.Limit).InclusiveBetween(1, 100);
    }
}
