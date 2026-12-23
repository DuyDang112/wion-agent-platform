using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;

namespace WionAgent.ControlPlane.Deployment.Features;

public sealed class RevokeDeploymentEndpoint : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes) => routes.MapGroup(RouteConsts.Deployments)
        .WithTags("Deployments")
        .MapPost("/{id:guid}/revoke", Handle)
        .RequireAuthorization("publish")
        .Produces(204);

    private static async Task<IResult> Handle(
        [FromRoute] Guid id,
        IRevokeDeploymentHandler handler,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(id, DeploymentHttp.Actor(http), cancellationToken);
        return DeploymentHttp.From(result);
    }
}
