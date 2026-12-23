using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class PublishHttpConnectionEndpoint : IResourceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPost(RouteConsts.HttpConnections, Handle)
            .WithTags("HTTP connections")
            .RequireAuthorization("project-admin")
            .Produces<HttpConnectionPublication>()
            .Produces(403)
            .Produces(409)
            .Produces(422);
    }

    private static async Task<IResult> Handle(
        [FromBody] HttpConnectionDefinition request,
        IPublishHttpConnectionHandler handler,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var actor = user.FindFirstValue("sub")!;
        var result = await handler.HandleAsync(request, actor, cancellationToken);
        return ResourceHttp.Map(result, ResourceHttp.Ok);
    }
}
