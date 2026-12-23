using FluentValidation;
using WionAgent.ControlPlane.Resources.Infrastructure;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class CompleteMcpOAuthRequestValidator : AbstractValidator<CompleteMcpOAuth>
{
    public CompleteMcpOAuthRequestValidator()
    {
        RuleFor(request => request.State).Must(state => state is { Length: 43 });
        RuleFor(request => request.Code).Must(code => code is { Length: >= 1 and <= 4096 });
    }
}
