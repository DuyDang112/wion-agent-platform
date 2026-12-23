using FluentValidation;
using WionAgent.ControlPlane.Resources.Domain;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class RotateHttpCredentialRequestValidator : AbstractValidator<RotateHttpCredential>
{
    public RotateHttpCredentialRequestValidator()
    {
        RuleFor(request => request.ExpectedRevision).Must(revision => ResourceRevision.IsValid(revision));
        RuleFor(request => request.ConnectionVersionId).NotEmpty();
    }
}
