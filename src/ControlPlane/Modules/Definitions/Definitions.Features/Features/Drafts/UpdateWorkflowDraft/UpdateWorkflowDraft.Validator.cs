using FluentValidation;

namespace WionAgent.ControlPlane.Definitions.Features;

public sealed class UpdateWorkflowDraftRequestValidator : AbstractValidator<WorkflowDraftWrite>
{
    public UpdateWorkflowDraftRequestValidator()
    {
        RuleFor(request => request.Id).NotEmpty();
        RuleFor(request => request.ExpectedRevision).InclusiveBetween(0, long.MaxValue - 1);
        RuleFor(request => request.Definition.Workflow).NotNull()
            .When(request => request.Definition is not null);
        RuleFor(request => request.Definition).NotNull();
    }
}
