using FluentValidation;

namespace WionAgent.ControlPlane.Definitions.Features;

public sealed class SaveTaskDraftRequestValidator : AbstractValidator<SaveTaskDraft>
{
    public SaveTaskDraftRequestValidator()
    {
        RuleFor(request => request.Definition).NotNull();
        RuleFor(request => request.Definition.Kind).NotEqual("mcp")
            .When(request => request.Definition is not null);
    }
}
