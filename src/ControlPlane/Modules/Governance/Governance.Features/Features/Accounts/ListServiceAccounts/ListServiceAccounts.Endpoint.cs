using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class ListServiceAccountsEndpoint : IGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.Governance + "/service-accounts", Handle)
            .WithTags("Governance")
            .RequireAuthorization("project-admin")
            .Produces<ServiceAccountInfo[]>();
    }

    private static async Task<IResult> Handle(
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        IListServiceAccountsHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(offset, limit, cancellationToken);
        return GovernanceHttp.Map(result, GovernanceHttp.Ok);
    }
}
