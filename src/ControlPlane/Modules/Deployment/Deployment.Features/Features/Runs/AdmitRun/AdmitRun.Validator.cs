using System.Text.Json;
using FluentValidation;

namespace WionAgent.ControlPlane.Deployment.Features;

public sealed class AdmitRunRequestValidator : AbstractValidator<AdmitRunRequest>
{
    public AdmitRunRequestValidator()
    {
        RuleFor(request => request.Input.ValueKind).Equal(JsonValueKind.Object);
    }
}
