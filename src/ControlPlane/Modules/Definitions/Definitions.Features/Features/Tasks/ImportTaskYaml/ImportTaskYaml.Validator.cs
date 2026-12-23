using FluentValidation;

namespace WionAgent.ControlPlane.Definitions.Features;

public sealed class ImportTaskYamlRequestValidator : AbstractValidator<TaskYamlImport>
{
    public ImportTaskYamlRequestValidator()
    {
        RuleFor(request => request.TaskYaml).Must(yaml => yaml is { Length: > 0 and <= 16_384 });
    }
}
