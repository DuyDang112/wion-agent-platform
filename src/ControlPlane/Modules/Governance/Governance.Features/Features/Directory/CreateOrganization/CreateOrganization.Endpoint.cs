using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.ControlPlane.Governance.Infrastructure;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class CreateOrganizationEndpoint : IDirectoryGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPost(RouteConsts.Organizations, Handle)
            .WithTags("Organizations")
            .Produces(201);
    }

    private static async Task<IResult> Handle(
        [FromBody] CreateOrganization request,
        IValidator<CreateOrganization> validator,
        IGovernanceRequestAccess access,
        HttpContext http,
        ClaimsPrincipal user,
        ICreateOrganizationHandler handler,
        CancellationToken cancellationToken)
    {
        if (!access.IsPlatformAdmin(http))
        {
            return ResultHttp.Problem("platform_admin_required", 403);
        }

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
