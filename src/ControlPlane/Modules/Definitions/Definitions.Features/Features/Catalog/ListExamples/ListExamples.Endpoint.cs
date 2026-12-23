using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;

namespace WionAgent.ControlPlane.Definitions.Features;

public sealed class ListExamplesEndpoint : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.Catalog + "/examples", Handle)
            .WithTags("Catalog")
            .RequireAuthorization("read")
            .Produces<string[]>();
    }

    private static async Task<IResult> Handle(
        IListExamplesHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(cancellationToken);
        return ResultHttp.Map(result, value => Results.Ok(value));
    }
}
