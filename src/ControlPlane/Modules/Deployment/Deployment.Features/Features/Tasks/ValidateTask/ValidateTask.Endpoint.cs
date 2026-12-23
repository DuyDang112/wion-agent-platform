using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.ControlPlane.Deployment.Infrastructure;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Deployment.Features;

public sealed class ValidateTaskEndpoint : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes) => routes.MapGroup(RouteConsts.Tasks)
        .WithTags("Declarative tasks")
        .MapPost("/validate", Handle)
        .RequireAuthorization("edit")
        .Produces<TaskPublication>().Produces(422);

    private static async Task<IResult> Handle(
        [FromBody] TaskDefinition request,
        IValidateTaskHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(request, cancellationToken);
        return DeploymentHttp.From(result, Results.Ok);
    }
}
