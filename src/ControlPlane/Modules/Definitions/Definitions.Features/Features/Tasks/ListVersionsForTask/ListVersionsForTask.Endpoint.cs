using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;

namespace WionAgent.ControlPlane.Definitions.Features;

public sealed class ListVersionsForTaskEndpoint : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.Tasks + "/{id:guid}/versions", Handle)
            .WithTags("Declarative tasks")
            .RequireAuthorization("read")
            .Produces<TaskVersionInfo[]>();
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid id,
        IValidator<TaskVersionPage> validator,
        IListVersionsForTaskHandler handler,
        CancellationToken cancellationToken,
        [FromQuery] int limit = 50,
        [FromQuery] int offset = 0)
    {
        var request = new TaskVersionPage(limit, offset);
        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return ResultHttp.Problem("request_invalid", StatusCodes.Status422UnprocessableEntity);
        }

        var result = await handler.HandleAsync(id, request, cancellationToken);
        return ResultHttp.Map(result, value => Results.Ok(value));
    }
}
