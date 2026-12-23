using FluentValidation;

namespace WionAgent.ControlPlane.Definitions.Features;

public sealed class UpdateAgentDraftRequestValidator : AbstractValidator<AgentDraftWrite>
{
    public UpdateAgentDraftRequestValidator()
    {
        RuleFor(request => request.Definition)
            .Must(definition => definition is { Kind: "agent", HandlerKey: null });
    }
}
