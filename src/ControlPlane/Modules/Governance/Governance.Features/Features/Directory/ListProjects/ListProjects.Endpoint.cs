using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class ListProjectsEndpoint : IDirectoryGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.Organization + "/projects", Handle)
            .WithTags("Projects")
            .Produces<DirectoryEntry[]>();
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid org,
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        ClaimsPrincipal user,
        IListProjectsHandler handler,
        CancellationToken cancellationToken)
    {
        var actor = user.FindFirstValue("sub")!;
        var result = await handler.HandleAsync(offset, limit, actor, cancellationToken);
        return GovernanceHttp.Map(result, GovernanceHttp.Ok);
    }
}
