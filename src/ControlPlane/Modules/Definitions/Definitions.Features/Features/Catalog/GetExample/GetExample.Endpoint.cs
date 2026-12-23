using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.ControlPlane.Contracts.Definitions;

namespace WionAgent.ControlPlane.Definitions.Features;

public sealed class GetExampleEndpoint : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.Catalog + "/examples/{name}", Handle)
            .WithTags("Catalog")
            .RequireAuthorization("read")
            .Produces<AuthoringRequest>();
    }

    private static async Task<IResult> Handle(
        [FromRoute] string name,
        IGetExampleHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(name, cancellationToken);
        return ResultHttp.Map(result, value => Results.Ok(value));
    }
}
