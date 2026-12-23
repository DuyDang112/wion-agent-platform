using FluentValidation;
using WionAgent.ControlPlane.Resources.Domain;
using WionAgent.ControlPlane.Resources.Infrastructure;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class SetMcpConnectionRequestValidator : AbstractValidator<SetMcpConnection>
{
    public SetMcpConnectionRequestValidator()
    {
        RuleFor(request => request.ServerId).NotEmpty();
        RuleFor(request => request.ExpectedRevision).Must(revision => ResourceRevision.IsValid(revision, true));
    }
}
