using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;
using WionAgent.BuildingBlocks.Infrastructure;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class SetRoleEndpoint : IGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPut(RouteConsts.Governance + "/roles/{id:guid}", Handle)
            .WithTags("Governance")
            .RequireAuthorization("project-admin")
            .Produces<ProjectRole>()
            .ProducesProblem(409)
            .ProducesProblem(422);
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid id,
        [FromBody] SetProjectRole request,
        IValidator<SetProjectRole> validator,
        ClaimsPrincipal user,
        ISetRoleHandler handler,
        CancellationToken cancellationToken)
    {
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
