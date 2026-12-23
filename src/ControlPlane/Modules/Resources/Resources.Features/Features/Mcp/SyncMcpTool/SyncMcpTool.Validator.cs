using FluentValidation;
using WionAgent.ControlPlane.Resources.Infrastructure;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class SyncMcpToolRequestValidator : AbstractValidator<SyncMcpTool>
{
    public SyncMcpToolRequestValidator()
    {
        RuleFor(request => request.ExpectedConnectionRevision).GreaterThan(0);
        RuleFor(request => request.ConfirmReadOnly).Equal(true);
    }
}
