using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;
using WionAgent.BuildingBlocks.Infrastructure;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class SetProjectModelEntitlementEndpoint : IGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPut("/model-entitlements/{id:guid}", Handle)
            .WithTags("Project model entitlements")
            .RequireAuthorization("project-admin")
            .Produces(204);
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid org,
        [FromRoute] Guid project,
        [FromRoute] Guid id,
        [FromBody] SetModelVersionEnabled request,
        IValidator<SetModelVersionEnabled> validator,
        ClaimsPrincipal user,
        ISetProjectModelEntitlementHandler handler,
        CancellationToken cancellationToken)
    {
        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return ResultHttp.Problem("request_invalid", 422);
        }

        var actor = user.FindFirstValue("sub")!;
        var result = await handler.HandleAsync(id, request, actor, cancellationToken);
        return GovernanceHttp.Map(result);
    }
}
