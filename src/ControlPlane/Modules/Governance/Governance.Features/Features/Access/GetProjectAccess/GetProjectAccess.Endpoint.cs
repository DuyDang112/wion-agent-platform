using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.ControlPlane.Governance.Infrastructure;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class GetProjectAccessEndpoint : IGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet("/access", Handle)
            .WithTags("Console access").Produces<ConsoleProjectAccess>();
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid org,
        [FromRoute] Guid project,
        IAuthorizationService authorization,
        HttpContext http,
        IGovernanceRequestAccess access,
        IGetProjectAccessHandler handler,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!access.IsHuman(http))
        {
            return ResultHttp.Problem("human_required", 403);
        }

        var result = await handler.HandleAsync(
            await ConsoleAuthorization.AllowsAsync(authorization, http, "read"),
            await ConsoleAuthorization.AllowsAsync(authorization, http, "edit"),
            await ConsoleAuthorization.AllowsAsync(authorization, http, "publish"),
            await ConsoleAuthorization.AllowsAsync(authorization, http, "operate"),
            await ConsoleAuthorization.AllowsAsync(authorization, http, "project-admin"),
            cancellationToken);
        return GovernanceHttp.Map(result, GovernanceHttp.Ok);
    }
}
