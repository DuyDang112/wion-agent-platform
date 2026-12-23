using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;

namespace WionAgent.ControlPlane.Definitions.Features;

public sealed record ArchiveDraftRequest(
    Guid Id,
    long ExpectedRevision);

public sealed class ArchiveDraftEndpoint : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapDelete(RouteConsts.GetDraft, Handle)
            .WithTags("Drafts")
            .RequireAuthorization("edit")
            .Produces(204)
            .ProducesProblem(409);
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid id,
        [FromQuery] long expectedRevision,
        IValidator<ArchiveDraftRequest> validator,
        IArchiveDraftHandler handler,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var request = new ArchiveDraftRequest(id, expectedRevision);
        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return ResultHttp.Problem("request_invalid", StatusCodes.Status422UnprocessableEntity);
        }

        var result = await handler.HandleAsync(request, user.FindFirstValue("sub")!, cancellationToken);
        return ResultHttp.Map(result, _ => Results.NoContent());
    }
}
