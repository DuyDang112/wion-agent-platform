using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class GetOrgMonthlyBudgetEndpoint : IDirectoryGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.Organization + "/budget/monthly", Handle)
            .WithTags("FinOps")
            .RequireAuthorization("org-admin")
            .Produces<MonthlyBudgetSummary>();
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid org,
        [FromQuery] DateOnly? month,
        IGetOrgMonthlyBudgetHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(month, cancellationToken);
        return GovernanceHttp.Map(result, GovernanceHttp.Ok);
    }
}
