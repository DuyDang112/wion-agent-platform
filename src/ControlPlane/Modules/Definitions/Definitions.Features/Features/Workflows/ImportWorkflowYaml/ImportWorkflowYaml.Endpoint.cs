using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.ControlPlane.Contracts.Definitions;

namespace WionAgent.ControlPlane.Definitions.Features;

public sealed record YamlImportRequest(
    string WorkflowYaml,
    string[] AgentYaml,
    string Provider = "mock",
    TaskVersionPin[]? TaskVersions = null);

public sealed class ImportWorkflowYamlEndpoint : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPost(RouteConsts.ImportWorkflowYaml, Handle)
            .WithTags("Workflow authoring")
            .RequireAuthorization("edit")
            .Produces<AuthoringRequest>()
            .ProducesProblem(422);
    }

    private static async Task<IResult> Handle(
        [FromBody] YamlImportRequest request,
        IValidator<YamlImportRequest> validator,
        IImportWorkflowYamlHandler handler,
        CancellationToken cancellationToken)
    {
        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return ResultHttp.Problem("request_invalid", StatusCodes.Status422UnprocessableEntity);
        }

        var result = await handler.HandleAsync(request, cancellationToken);
        return ResultHttp.Map(result, value => Results.Ok(value));
    }
}
