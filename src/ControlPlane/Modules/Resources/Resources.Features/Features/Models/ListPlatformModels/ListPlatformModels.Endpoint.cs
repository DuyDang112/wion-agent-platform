using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class ListPlatformModelsEndpoint : IPlatformResourceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.PlatformModels, Handle)
            .WithTags("Platform model catalog")
            .Produces<RegisteredModelVersion[]>();
    }

    private static async Task<IResult> Handle(
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        IListPlatformModelsHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(offset, limit, cancellationToken);
        return ResourceHttp.Map(result, ResourceHttp.Ok);
    }
}
