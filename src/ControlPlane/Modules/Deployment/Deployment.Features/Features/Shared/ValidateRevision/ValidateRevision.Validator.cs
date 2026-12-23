using FluentValidation;

namespace WionAgent.ControlPlane.Deployment.Features;

public sealed class ValidateRevisionRequestValidator : AbstractValidator<RevisionRequest>
{
    public ValidateRevisionRequestValidator()
    {
        RuleFor(request => request.ExpectedRevision).GreaterThan(0);
    }
}
