using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;
using WionAgent.BuildingBlocks.Infrastructure;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class SetRoleBindingEndpoint : IGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPut(RouteConsts.Governance + "/role-bindings", Handle)
            .WithTags("Governance")
            .RequireAuthorization("project-admin")
            .Produces(204)
            .ProducesProblem(404);
    }

    private static async Task<IResult> Handle(
        [FromBody] RoleBinding request,
        IValidator<RoleBinding> validator,
        ClaimsPrincipal user,
        ISetRoleBindingHandler handler,
        CancellationToken cancellationToken)
    {
        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return ResultHttp.Problem("request_invalid", 422);
        }

        var actor = user.FindFirstValue("sub")!;
        var result = await handler.HandleAsync(request, actor, cancellationToken);
        return GovernanceHttp.Map(result);
    }
}
