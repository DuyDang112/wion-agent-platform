using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Definitions.Features;

public sealed class ListBusinessWorkflowsEndpoint : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.Catalog + "/workflows", Handle)
            .WithTags("Catalog")
            .RequireAuthorization("read")
            .Produces<WorkflowDefinition[]>();
    }

    private static async Task<IResult> Handle(
        IListBusinessWorkflowsHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(cancellationToken);
        return ResultHttp.Map(result, value => Results.Ok(value));
    }
}
