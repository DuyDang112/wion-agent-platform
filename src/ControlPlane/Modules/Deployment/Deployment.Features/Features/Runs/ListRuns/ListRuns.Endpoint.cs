using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;

namespace WionAgent.ControlPlane.Deployment.Features;

public sealed record ListRunsRequest(
    string? Status,
    Guid? DeploymentId,
    int Offset,
    int Limit);

public sealed record RunSummary(
    Guid RunId,
    Guid DeploymentId,
    string Status,
    decimal Limit,
    decimal Reserved,
    decimal Spent,
    long Revision,
    DateTimeOffset CreatedAt);

public sealed class ListRunsEndpoint : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapGet(RouteConsts.Runs + "/", Handle)
            .WithTags("Runs")
            .RequireAuthorization("read")
            .Produces<RunSummary[]>()
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
    }

    private static async Task<IResult> Handle(
        [FromQuery] string? status,
        [FromQuery] string? deploymentId,
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        IValidator<ListRunsRequest> validator,
        IListRunsHandler handler,
        CancellationToken cancellationToken)
    {
        Guid? deployment = null;
        if (deploymentId is not null)
        {
            if (!Guid.TryParseExact(deploymentId, "D", out var id) || id == Guid.Empty)
            {
                return DeploymentHttp.Invalid();
            }

            deployment = id;
        }

        var request = new ListRunsRequest(status, deployment, offset ?? 0, limit ?? 50);
        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return DeploymentHttp.Invalid();
        }

        var result = await handler.HandleAsync(request, cancellationToken);
        return ResultHttp.Map(result, value => Results.Ok(value));
    }
}
