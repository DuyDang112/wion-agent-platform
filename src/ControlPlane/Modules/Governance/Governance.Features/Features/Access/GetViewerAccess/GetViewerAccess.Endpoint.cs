using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.ControlPlane.Governance.Infrastructure;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class GetViewerAccessEndpoint : IDirectoryGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet("/access", Handle)
            .WithTags("Console access").Produces<ConsoleViewer>();
    }

    private static async Task<IResult> Handle(
        HttpContext http,
        IGovernanceRequestAccess access,
        IGetViewerAccessHandler handler,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!access.IsHuman(http))
        {
            return ResultHttp.Problem("human_required", 403);
        }

        var subject = http.User.FindFirstValue("sub")!;
        var result = await handler.HandleAsync(
            subject,
            http.User.FindFirstValue("name") ?? subject,
            access.IsPlatformAdmin(http),
            cancellationToken);
        return GovernanceHttp.Map(result, GovernanceHttp.Ok);
    }
}
