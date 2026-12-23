using FluentValidation;
using WionAgent.ControlPlane.Resources.Domain;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class SetProviderCredentialRequestValidator : AbstractValidator<OrganizationProviderChange>
{
    public SetProviderCredentialRequestValidator()
    {
        RuleFor(request => request.ExpectedRevision).Must(revision => ResourceRevision.IsValid(revision, true));
    }
}
