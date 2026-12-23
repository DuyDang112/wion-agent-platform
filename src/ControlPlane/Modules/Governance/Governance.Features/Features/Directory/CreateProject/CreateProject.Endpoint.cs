using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;
using WionAgent.BuildingBlocks.Infrastructure;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class CreateProjectEndpoint : IDirectoryGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPost(RouteConsts.Organization + "/projects", Handle)
            .WithTags("Projects")
            .RequireAuthorization("org-admin")
            .Produces(201);
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid org,
        [FromBody] CreateProject request,
        IValidator<CreateProject> validator,
        ClaimsPrincipal user,
        ICreateProjectHandler handler,
        CancellationToken cancellationToken)
    {
        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return ResultHttp.Problem("request_invalid", 422);
        }

        var actor = user.FindFirstValue("sub")!;
        var result = await handler.HandleAsync(request, actor, cancellationToken);
        return GovernanceHttp.Map(result, created => Results.Created(created.Location, new { created.Id }));
    }
}
