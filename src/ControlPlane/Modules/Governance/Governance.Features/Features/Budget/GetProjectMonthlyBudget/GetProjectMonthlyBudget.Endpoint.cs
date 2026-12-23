using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class GetProjectMonthlyBudgetEndpoint : IGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.FinOps + "/monthly/", Handle)
            .WithTags("FinOps")
            .RequireAuthorization("read")
            .Produces<MonthlyBudgetSummary>();
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid org,
        [FromRoute] Guid project,
        [FromQuery] DateOnly? month,
        IGetProjectMonthlyBudgetHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(month, cancellationToken);
        return GovernanceHttp.Map(result, GovernanceHttp.Ok);
    }
}
