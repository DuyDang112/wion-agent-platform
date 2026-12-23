using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class DiscoverMcpToolsEndpoint : IResourceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPost(RouteConsts.Mcp + "/connections/{id:guid}/discover", Handle)
            .WithTags("Project MCP registry")
            .RequireAuthorization("project-admin");
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid id,
        IDiscoverMcpToolsHandler handler,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var actor = user.FindFirstValue("sub")!;
        var result = await handler.HandleAsync(id, actor, cancellationToken);
        return ResourceHttp.Map(result, ResourceHttp.Ok);
    }
}
