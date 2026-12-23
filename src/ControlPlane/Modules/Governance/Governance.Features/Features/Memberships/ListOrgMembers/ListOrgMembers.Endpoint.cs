using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class ListOrgMembersEndpoint : IDirectoryGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.Organization + "/members", Handle)
            .WithTags("Memberships")
            .RequireAuthorization("org-admin");
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid org,
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        IListOrgMembersHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(offset, limit, cancellationToken);
        return GovernanceHttp.Map(result, GovernanceHttp.Ok);
    }
}
