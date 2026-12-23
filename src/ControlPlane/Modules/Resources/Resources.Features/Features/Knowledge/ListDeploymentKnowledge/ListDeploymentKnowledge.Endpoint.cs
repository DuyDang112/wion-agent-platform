using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class ListDeploymentKnowledgeEndpoint : IResourceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.Knowledge, Handle)
            .WithTags("Deployments")
            .RequireAuthorization("read")
            .Produces<KnowledgeAccessSummary[]>();
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid id,
        IListDeploymentKnowledgeHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(id, cancellationToken);
        return ResourceHttp.Map(result, ResourceHttp.Ok);
    }
}
