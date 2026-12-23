using FluentValidation;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class ImportHttpConnectionYamlRequestValidator : AbstractValidator<HttpConnectionYamlImport>
{
    public ImportHttpConnectionYamlRequestValidator()
    {
        RuleFor(request => request.ConnectionYaml).Must(yaml => yaml is { Length: > 0 and <= 16_384 });
    }
}
