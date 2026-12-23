using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class ListProjectMembersEndpoint : IGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet("/members", Handle)
            .WithTags("Memberships")
            .RequireAuthorization("project-admin")
            .Produces<MembershipEntry[]>();
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid org,
        [FromRoute] Guid project,
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        IListProjectMembersHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(offset, limit, cancellationToken);
        return GovernanceHttp.Map(result, GovernanceHttp.Ok);
    }
}
