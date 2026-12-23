using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class ListOrgModelEntitlementsEndpoint : IDirectoryGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.Organization + "/model-entitlements/", Handle)
            .WithTags("Organization model entitlements")
            .RequireAuthorization("org-admin")
            .Produces<ModelEntitlement[]>();
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid org,
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        IListOrgModelEntitlementsHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(offset, limit, cancellationToken);
        return GovernanceHttp.Map(result, GovernanceHttp.Ok);
    }
}
