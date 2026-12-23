using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class ListEffectiveModelsEndpoint : IResourceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.EffectiveModels, Handle)
            .WithTags("Models")
            .RequireAuthorization("read")
            .Produces<ProjectModel[]>();
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid org,
        [FromRoute] Guid project,
        IListEffectiveModelsHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(cancellationToken);
        return ResourceHttp.Map(result, ResourceHttp.Ok);
    }
}
