using FluentValidation;
using WionAgent.ControlPlane.Resources.Infrastructure;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class RegisterMcpToolRequestValidator : AbstractValidator<RegisterMcpTool>
{
    public RegisterMcpToolRequestValidator()
    {
        RuleFor(request => request.Id).NotEmpty();
        RuleFor(request => request.ConnectionId).NotEmpty();
        RuleFor(request => request.Version).GreaterThan(0);
    }
}
