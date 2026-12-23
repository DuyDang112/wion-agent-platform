using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class ListHttpConnectionVersionsEndpoint : IResourceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.HttpConnections + "/{id:guid}/versions", Handle)
            .WithTags("HTTP connections")
            .RequireAuthorization("read")
            .Produces<HttpConnectionVersionsPage>()
            .Produces(404)
            .Produces(422);
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid id,
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        IListHttpConnectionVersionsHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(id, offset, limit, cancellationToken);
        return ResourceHttp.Map(result, ResourceHttp.Ok);
    }
}
