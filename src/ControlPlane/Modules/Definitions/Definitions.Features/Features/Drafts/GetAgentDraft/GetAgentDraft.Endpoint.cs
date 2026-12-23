using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.ControlPlane.Contracts.Definitions;

namespace WionAgent.ControlPlane.Definitions.Features;

public sealed class GetAgentDraftEndpoint : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.GetDraft, Handle)
            .WithTags("Drafts")
            .RequireAuthorization("read")
            .Produces<DraftDetail>()
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid id,
        IGetAgentDraftHandler handler,
        CancellationToken cancellationToken)
    {
        var draft = await handler.HandleAsync(id, cancellationToken);
        return ResultHttp.Map(draft, value => Results.Ok(value));
    }
}
