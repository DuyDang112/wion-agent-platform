using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class ListProviderCredentialMetadataEndpoint : IOrganizationResourceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.OrganizationProviders + "/", Handle)
            .WithTags("Organization model providers")
            .RequireAuthorization("org-admin");
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid org,
        IListProviderCredentialMetadataHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(cancellationToken);
        return ResourceHttp.Map(result, ResourceHttp.Ok);
    }
}
