using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class RevokeKnowledgeAccessEndpoint : IGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPost("/deployments/{id:guid}/knowledge/{document:guid}/revoke", Handle)
            .WithTags("Deployments")
            .RequireAuthorization("publish")
            .Produces(204);
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid id,
        [FromRoute] Guid document,
        ClaimsPrincipal user,
        IRevokeKnowledgeAccessHandler handler,
        CancellationToken cancellationToken)
    {
        var actor = user.FindFirstValue("sub")!;
        var result = await handler.HandleAsync(id, document, actor, cancellationToken);
        return GovernanceHttp.Map(result);
    }
}
