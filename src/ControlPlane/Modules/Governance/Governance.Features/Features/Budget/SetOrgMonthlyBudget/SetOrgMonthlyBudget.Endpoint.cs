using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;
using WionAgent.BuildingBlocks.Infrastructure;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class SetOrgMonthlyBudgetEndpoint : IDirectoryGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPut(RouteConsts.Organization + "/budget/monthly", Handle)
            .WithTags("FinOps")
            .RequireAuthorization("org-admin")
            .Produces(204)
            .ProducesProblem(409);
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid org,
        [FromBody] MonthlyBudgetLimit request,
        IValidator<MonthlyBudgetLimit> validator,
        ClaimsPrincipal user,
        ISetOrgMonthlyBudgetHandler handler,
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
