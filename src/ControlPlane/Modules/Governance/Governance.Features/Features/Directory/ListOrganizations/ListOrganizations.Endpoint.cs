using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class ListOrganizationsEndpoint : IDirectoryGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.Organizations, Handle)
            .WithTags("Organizations")
            .Produces<DirectoryEntry[]>();
    }

    private static async Task<IResult> Handle(
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        ClaimsPrincipal user,
        IListOrganizationsHandler handler,
        CancellationToken cancellationToken)
    {
        var actor = user.FindFirstValue("sub")!;
        var result = await handler.HandleAsync(offset, limit, actor, cancellationToken);
        return GovernanceHttp.Map(result, GovernanceHttp.Ok);
    }
}
