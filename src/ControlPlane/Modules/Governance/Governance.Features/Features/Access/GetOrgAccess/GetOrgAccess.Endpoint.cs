using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.ControlPlane.Governance.Infrastructure;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class GetOrgAccessEndpoint : IDirectoryGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.Organization + "/access", Handle)
            .WithTags("Console access").Produces<ConsoleOrganizationAccess>();
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid org,
        IAuthorizationService authorization,
        HttpContext http,
        IGovernanceRequestAccess access,
        IGetOrgAccessHandler handler,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!access.IsHuman(http))
        {
            return ResultHttp.Problem("human_required", 403);
        }

        if (!access.IsOrganizationVisible(http))
        {
            return ResultHttp.Problem("organization_access_denied", 403);
        }

        var admin = await ConsoleAuthorization.AllowsAsync(authorization, http, "org-admin");
        var result = await handler.HandleAsync(admin, cancellationToken);
        return GovernanceHttp.Map(result, GovernanceHttp.Ok);
    }
}
