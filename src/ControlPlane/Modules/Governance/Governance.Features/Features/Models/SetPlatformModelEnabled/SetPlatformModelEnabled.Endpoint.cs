using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class SetPlatformModelEnabledEndpoint : IPlatformGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPut(RouteConsts.PlatformModels + "/{id:guid}", Handle)
            .WithTags("Platform model catalog")
            .Produces(204);
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid id,
        [FromBody] SetModelVersionEnabled request,
        ClaimsPrincipal user,
        ISetPlatformModelEnabledHandler handler,
        CancellationToken cancellationToken)
    {
        var actor = user.FindFirstValue("sub")!;
        var result = await handler.HandleAsync(id, request, actor, cancellationToken);
        return GovernanceHttp.Map(result);
    }
}
