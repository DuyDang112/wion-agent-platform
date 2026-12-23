using FluentValidation;

namespace WionAgent.ControlPlane.Deployment.Features;

public sealed class ListRunsRequestValidator : AbstractValidator<ListRunsRequest>
{
    public ListRunsRequestValidator()
    {
        RuleFor(request => request.Status).Must(status => status is null
            or "accepted" or "running" or "cancel_requested" or "completed"
            or "failed" or "needs_reconciliation" or "canceled");
        RuleFor(request => request.Offset).InclusiveBetween(0, 10_000);
        RuleFor(request => request.Limit).InclusiveBetween(1, 100);
    }
}
