using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class ListPlatformModelAuditEndpoint : IPlatformGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.PlatformModels + "/audit", Handle)
            .WithTags("Platform model catalog")
            .Produces<PlatformModelAudit[]>();
    }

    private static async Task<IResult> Handle(
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        IListPlatformModelAuditHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(offset, limit, cancellationToken);
        return GovernanceHttp.Map(result, GovernanceHttp.Ok);
    }
}
