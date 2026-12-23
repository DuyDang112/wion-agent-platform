using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class ListHttpOperationVersionsEndpoint : IResourceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.HttpConnections + "/{id:guid}/versions/{version:guid}/operations", Handle)
            .WithTags("HTTP connections")
            .RequireAuthorization("read")
            .Produces<HttpOperationVersionsPage>()
            .Produces(404)
            .Produces(422);
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid id,
        [FromRoute] Guid version,
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        IListHttpOperationVersionsHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(id, version, offset, limit, cancellationToken);
        return ResourceHttp.Map(result, ResourceHttp.Ok);
    }
}
