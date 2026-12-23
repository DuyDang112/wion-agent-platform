using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class ListMonthlyProjectCostsEndpoint : IDirectoryGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.Organization + "/budget/monthly/projects", Handle)
            .WithTags("FinOps")
            .RequireAuthorization("org-admin")
            .Produces<MonthlyProjectCost[]>();
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid org,
        [FromQuery] DateOnly? month,
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        IListMonthlyProjectCostsHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(month, offset, limit, cancellationToken);
        return GovernanceHttp.Map(result, GovernanceHttp.Ok);
    }
}
