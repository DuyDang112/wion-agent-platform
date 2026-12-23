using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.ControlPlane.Contracts.Definitions;

namespace WionAgent.ControlPlane.Definitions.Features;

public sealed record ListDraftsRequest(
    string? Kind,
    int Offset,
    int Limit);

public sealed class ListDraftsEndpoint : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.Drafts + "/", Handle)
            .WithTags("Drafts")
            .RequireAuthorization("read")
            .Produces<DraftSummary[]>();
    }

    private static async Task<IResult> Handle(
        [FromQuery] string? kind,
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        IValidator<ListDraftsRequest> validator,
        IListDraftsHandler handler,
        CancellationToken cancellationToken)
    {
        var request = new ListDraftsRequest(kind, offset ?? 0, limit ?? 50);
        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return ResultHttp.Problem("request_invalid", StatusCodes.Status422UnprocessableEntity);
        }

        var result = await handler.HandleAsync(request, cancellationToken);
        return ResultHttp.Map(result, value => Results.Ok(value));
    }
}
