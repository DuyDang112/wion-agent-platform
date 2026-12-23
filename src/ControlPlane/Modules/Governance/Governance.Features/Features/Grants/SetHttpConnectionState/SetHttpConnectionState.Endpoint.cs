using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;
using WionAgent.BuildingBlocks.Infrastructure;

namespace WionAgent.ControlPlane.Governance.Features;

public sealed class SetHttpConnectionStateEndpoint : IGovernanceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPut("/connections/{id:guid}/state", Handle)
            .WithTags("HTTP connections")
            .RequireAuthorization("project-admin")
            .Produces(200)
            .Produces(403)
            .Produces(409);
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid id,
        [FromBody] SetHttpConnectionState request,
        IValidator<SetHttpConnectionState> validator,
        ClaimsPrincipal user,
        ISetHttpConnectionStateHandler handler,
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
