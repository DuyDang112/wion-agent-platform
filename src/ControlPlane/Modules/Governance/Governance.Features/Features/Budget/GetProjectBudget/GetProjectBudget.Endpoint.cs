using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class GetProjectBudgetEndpoint : IGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.FinOps + "/budget", Handle)
            .WithTags("FinOps")
            .RequireAuthorization("read")
            .Produces<ProjectBudgetSummary>();
    }

    private static async Task<IResult> Handle(
        IGetProjectBudgetHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(cancellationToken);
        return GovernanceHttp.Map(result, GovernanceHttp.Ok);
    }
}
