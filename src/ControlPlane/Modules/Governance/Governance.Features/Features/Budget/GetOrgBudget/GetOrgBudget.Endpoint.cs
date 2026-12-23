using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class GetOrgBudgetEndpoint : IDirectoryGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.Organization + "/budget", Handle)
            .WithTags("FinOps")
            .RequireAuthorization("org-admin");
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid org,
        IGetOrgBudgetHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(cancellationToken);
        return GovernanceHttp.Map(result, GovernanceHttp.Ok);
    }
}
