using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class SetProviderCredentialEndpoint : IOrganizationResourceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPut(RouteConsts.OrganizationProviders + "/{provider}", Handle)
            .WithTags("Organization model providers")
            .RequireAuthorization("org-admin");
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid org,
        [FromRoute] string provider,
        [FromBody] OrganizationProviderChange request,
        IValidator<OrganizationProviderChange> validator,
        ISetProviderCredentialHandler handler,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return ResourceHttp.Invalid();
        }

        var actor = user.FindFirstValue("sub")!;
        var result = await handler.HandleAsync(provider, request, actor, cancellationToken);
        return ResourceHttp.Map(result);
    }
}
