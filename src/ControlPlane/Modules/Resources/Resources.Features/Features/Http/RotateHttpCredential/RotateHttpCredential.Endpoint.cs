using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class RotateHttpCredentialEndpoint : IResourceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPut(RouteConsts.HttpConnections + "/{id:guid}/credential", Handle)
            .WithTags("HTTP connections")
            .RequireAuthorization("project-admin")
            .Produces(200)
            .Produces(403)
            .Produces(404)
            .Produces(409)
            .Produces(503);
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid id,
        [FromBody] RotateHttpCredential request,
        IValidator<RotateHttpCredential> validator,
        IRotateHttpCredentialHandler handler,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return ResourceHttp.Invalid();
        }

        var actor = user.FindFirstValue("sub")!;
        var result = await handler.HandleAsync(id, request, actor, cancellationToken);
        return ResourceHttp.Map(result, ResourceHttp.Ok);
    }
}
