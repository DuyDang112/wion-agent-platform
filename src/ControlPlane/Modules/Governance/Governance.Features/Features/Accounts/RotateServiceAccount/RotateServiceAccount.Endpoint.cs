using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;
using WionAgent.BuildingBlocks.Infrastructure;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class RotateServiceAccountEndpoint : IGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPost(RouteConsts.Governance + "/service-accounts/{id:guid}/rotate", Handle)
            .WithTags("Governance")
            .RequireAuthorization("project-admin")
            .Produces<IssuedServiceAccount>()
            .ProducesProblem(409);
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid id,
        [FromBody] RotateServiceAccount request,
        IValidator<RotateServiceAccount> validator,
        HttpContext http,
        ClaimsPrincipal user,
        IRotateServiceAccountHandler handler,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return ResultHttp.Problem("request_invalid", 422);
        }

        var actor = user.FindFirstValue("sub")!;
        var result = await handler.HandleAsync(id, request, actor, cancellationToken);
        return GovernanceHttp.Map(result, GovernanceHttp.Ok);
    }
}
