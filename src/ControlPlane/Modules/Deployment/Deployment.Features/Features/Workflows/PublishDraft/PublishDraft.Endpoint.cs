using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;

namespace WionAgent.ControlPlane.Deployment.Features;

public sealed class PublishDraftEndpoint : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes) => routes.MapGroup(RouteConsts.Drafts)
        .WithTags("Drafts")
        .MapPost("/{id:guid}/publish", Handle)
        .RequireAuthorization("publish")
        .Produces<PublicationResult>().ProducesProblem(409).ProducesProblem(422);

    private static async Task<IResult> Handle(
        [FromRoute] Guid id,
        [FromBody] RevisionRequest request,
        IValidator<RevisionRequest> validator,
        IPublishDraftHandler handler,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (!(await validator.ValidateAsync(request, cancellationToken)).IsValid)
        {
            return DeploymentHttp.Invalid();
        }

        var result = await handler.HandleAsync(id, request, DeploymentHttp.Actor(http), cancellationToken);
        return DeploymentHttp.From(result, Results.Ok);
    }
}
