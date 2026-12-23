using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.ControlPlane.Deployment.Infrastructure;

namespace WionAgent.ControlPlane.Deployment.Features;

public sealed class PublishTaskEndpoint : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes) => routes.MapGroup(RouteConsts.Tasks)
        .WithTags("Declarative tasks")
        .MapPost("/{id:guid}/publish", Handle)
        .RequireAuthorization("publish")
        .Produces<TaskPublication>().Produces(403).Produces(409).Produces(422);

    private static async Task<IResult> Handle(
        [FromRoute] Guid id,
        [FromBody] RevisionRequest request,
        IValidator<RevisionRequest> validator,
        IPublishTaskHandler handler,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (id == Guid.Empty || !(await validator.ValidateAsync(request, cancellationToken)).IsValid)
        {
            return DeploymentHttp.Invalid();
        }

        var result = await handler.HandleAsync(
            id, request.ExpectedRevision, DeploymentHttp.Actor(http), cancellationToken);
        return DeploymentHttp.From(result, Results.Ok);
    }
}
