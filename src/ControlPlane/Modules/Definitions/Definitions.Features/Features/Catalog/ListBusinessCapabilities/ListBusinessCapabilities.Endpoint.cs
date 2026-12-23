using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Definitions.Features;

public sealed class ListBusinessCapabilitiesEndpoint : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.Catalog + "/capabilities", Handle)
            .WithTags("Catalog")
            .RequireAuthorization("read")
            .Produces<CapabilityDefinition[]>();
    }

    private static async Task<IResult> Handle(
        IListBusinessCapabilitiesHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(cancellationToken);
        return ResultHttp.Map(result, value => Results.Ok(value));
    }
}
