using FluentValidation;

namespace WionAgent.ControlPlane.Definitions.Features;

public sealed class ArchiveDraftRequestValidator : AbstractValidator<ArchiveDraftRequest>
{
    public ArchiveDraftRequestValidator()
    {
        RuleFor(request => request.ExpectedRevision).InclusiveBetween(1, long.MaxValue - 1);
    }
}
