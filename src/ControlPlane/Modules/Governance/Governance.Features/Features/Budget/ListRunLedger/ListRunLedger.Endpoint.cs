using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class ListRunLedgerEndpoint : IGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.FinOps + "/runs/{run:guid}/ledger", Handle)
            .WithTags("FinOps")
            .RequireAuthorization("read")
            .Produces<UsageLedgerEntry[]>();
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid run,
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        IListRunLedgerHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(run, offset, limit, cancellationToken);
        return GovernanceHttp.Map(result, GovernanceHttp.Ok);
    }
}
