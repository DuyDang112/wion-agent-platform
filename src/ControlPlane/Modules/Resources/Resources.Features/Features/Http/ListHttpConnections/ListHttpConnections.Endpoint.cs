using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class ListHttpConnectionsEndpoint : IResourceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.HttpConnections, Handle)
            .WithTags("HTTP connections")
            .RequireAuthorization("read")
            .Produces<HttpConnectionSummary[]>()
            .Produces(422);
    }

    private static async Task<IResult> Handle(
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        IListHttpConnectionsHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(offset, limit, cancellationToken);
        return ResourceHttp.Map(result, ResourceHttp.Ok);
    }
}
