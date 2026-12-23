using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;
using WionAgent.BuildingBlocks.Infrastructure;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class SetProjectSettingsEndpoint : IGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPut("/settings", Handle)
            .WithTags("Project Settings")
            .RequireAuthorization("project-admin")
            .Produces<ProjectSettings>();
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid org,
        [FromRoute] Guid project,
        [FromBody] ProjectSettings request,
        IValidator<ProjectSettings> validator,
        ClaimsPrincipal user,
        ISetProjectSettingsHandler handler,
        CancellationToken cancellationToken)
    {
        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return ResultHttp.Problem("request_invalid", 422);
        }

        var actor = user.FindFirstValue("sub")!;
        var result = await handler.HandleAsync(request, actor, cancellationToken);
        return GovernanceHttp.Map(result, GovernanceHttp.Ok);
    }
}
