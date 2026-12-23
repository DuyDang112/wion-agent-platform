using FluentValidation;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class RegisterMcpServerRequestValidator : AbstractValidator<RegisterMcpServer>
{
    public RegisterMcpServerRequestValidator()
    {
        RuleFor(request => request.Id).NotEmpty();
    }
}
