using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.ControlPlane.Governance.Infrastructure;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class GetOrganizationEndpoint : IDirectoryGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.Organization, Handle)
            .WithTags("Organizations")
            .Produces<DirectoryEntry>();
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid org,
        IGovernanceRequestAccess access,
        HttpContext http,
        IGetOrganizationHandler handler,
        CancellationToken cancellationToken)
    {
        if (!access.IsOrganizationVisible(http))
        {
            return ResultHttp.Problem("organization_access_denied", 403);
        }

        var result = await handler.HandleAsync(cancellationToken);
        return GovernanceHttp.Map(result, GovernanceHttp.Ok);
    }
}
