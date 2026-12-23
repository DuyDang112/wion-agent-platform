using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class RevokeServiceAccountEndpoint : IGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPost(RouteConsts.Governance + "/service-accounts/{id:guid}/revoke", Handle)
            .WithTags("Governance")
            .RequireAuthorization("project-admin")
            .Produces<ServiceAccountInfo>()
            .ProducesProblem(409);
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid id,
        [FromBody] RotateServiceAccount request,
        HttpContext http,
        ClaimsPrincipal user,
        IRevokeServiceAccountHandler handler,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        var actor = user.FindFirstValue("sub")!;
        var result = await handler.HandleAsync(id, request, actor, cancellationToken);
        return GovernanceHttp.Map(result, GovernanceHttp.Ok);
    }
}
