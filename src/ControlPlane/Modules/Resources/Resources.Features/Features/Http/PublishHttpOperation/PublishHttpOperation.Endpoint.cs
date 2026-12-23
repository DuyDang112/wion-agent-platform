using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class PublishHttpOperationEndpoint : IResourceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPost(RouteConsts.HttpConnections + "/{id:guid}/operations/publish", Handle)
            .WithTags("HTTP connections")
            .RequireAuthorization("project-admin")
            .Produces<HttpOperationPublication>()
            .Produces(403)
            .Produces(404)
            .Produces(409)
            .Produces(422);
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid id,
        [FromBody] PublishHttpOperation request,
        IPublishHttpOperationHandler handler,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var actor = user.FindFirstValue("sub")!;
        var result = await handler.HandleAsync(id, request, actor, cancellationToken);
        return ResourceHttp.Map(result, ResourceHttp.Ok);
    }
}
