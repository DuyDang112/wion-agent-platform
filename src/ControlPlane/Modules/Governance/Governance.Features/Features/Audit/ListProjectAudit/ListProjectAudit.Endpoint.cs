using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class ListProjectAuditEndpoint : IGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet("/audit", Handle)
            .WithTags("Audit")
            .RequireAuthorization("read")
            .Produces<AuditEntry[]>();
    }

    private static async Task<IResult> Handle(
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        IListProjectAuditHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(offset, limit, cancellationToken);
        return GovernanceHttp.Map(result, GovernanceHttp.Ok);
    }
}
