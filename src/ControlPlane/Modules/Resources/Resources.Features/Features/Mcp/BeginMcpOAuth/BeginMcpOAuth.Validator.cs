using FluentValidation;
using WionAgent.ControlPlane.Resources.Infrastructure;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class BeginMcpOAuthRequestValidator : AbstractValidator<BeginMcpOAuth>
{
    public BeginMcpOAuthRequestValidator()
    {
        RuleFor(request => request.ConnectionId).NotEmpty();
        RuleFor(request => request.ExpectedRevision).GreaterThan(0);
    }
}
