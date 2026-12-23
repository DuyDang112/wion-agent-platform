using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.ControlPlane.Contracts.Definitions;

namespace WionAgent.ControlPlane.Deployment.Features;

public sealed class ValidateWorkflowEndpoint : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes) => routes.MapGroup(RouteConsts.Workflows)
        .WithTags("Workflow authoring")
        .MapPost("/validate", Handle)
        .RequireAuthorization("edit")
        .Produces<CompilationPreview>().ProducesProblem(422);

    private static async Task<IResult> Handle(
        [FromBody] AuthoringRequest request,
        IValidateWorkflowHandler handler,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(request, cancellationToken);
        return DeploymentHttp.From(result, Results.Ok);
    }
}
