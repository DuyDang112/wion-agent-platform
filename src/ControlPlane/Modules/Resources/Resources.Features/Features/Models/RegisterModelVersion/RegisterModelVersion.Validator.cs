using FluentValidation;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class RegisterModelVersionRequestValidator : AbstractValidator<RegisterModelVersion>
{
    public RegisterModelVersionRequestValidator()
    {
        RuleFor(request => request.Provider).Must(provider => provider is "mock" or "openai" or "anthropic" or "local");
    }
}
