using FluentValidation;

namespace WionAgent.ControlPlane.Definitions.Features;

public sealed class ImportWorkflowYamlRequestValidator : AbstractValidator<YamlImportRequest>
{
    public ImportWorkflowYamlRequestValidator()
    {
        RuleFor(request => request.WorkflowYaml).Must(yaml => yaml is { Length: > 0 and <= 65536 });
        RuleFor(request => request.AgentYaml).Must(yamls => yamls is { Length: <= 8 } &&
            yamls.All(yaml => yaml is { Length: > 0 and <= 65536 }));
        RuleFor(request => request.Provider).Must(provider => provider is "mock" or "openai" or "anthropic" or "local");
    }
}
