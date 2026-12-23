using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;
using WionAgent.BuildingBlocks.Infrastructure;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class SetProjectBudgetEndpoint : IGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPut(RouteConsts.FinOps + "/budget", Handle)
            .WithTags("FinOps")
            .RequireAuthorization("project-admin");
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid org,
        [FromRoute] Guid project,
        [FromBody] BudgetLimitRequest request,
        IValidator<BudgetLimitRequest> validator,
        ClaimsPrincipal user,
        ISetProjectBudgetHandler handler,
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
