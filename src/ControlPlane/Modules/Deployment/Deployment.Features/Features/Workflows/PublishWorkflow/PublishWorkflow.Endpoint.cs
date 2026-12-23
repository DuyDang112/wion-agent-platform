using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.ControlPlane.Contracts.Definitions;

namespace WionAgent.ControlPlane.Deployment.Features;

public sealed class PublishWorkflowEndpoint : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes) => routes.MapGroup(RouteConsts.Workflows)
        .WithTags("Workflow authoring")
        .MapPost("/publish", Handle)
        .RequireAuthorization("publish")
        .Produces<PublicationResult>().ProducesProblem(422).ProducesProblem(409);

    private static async Task<IResult> Handle(
        [FromBody] AuthoringRequest request,
        IPublishWorkflowHandler handler,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(request, DeploymentHttp.Actor(http), cancellationToken);
        return DeploymentHttp.From(result, Results.Ok);
    }
}
