using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Definitions.Features;

public sealed record TaskYamlImport(string TaskYaml);

public sealed class ImportTaskYamlEndpoint : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPost(RouteConsts.Tasks + "/import-yaml", Handle)
            .WithTags("Declarative tasks")
            .RequireAuthorization("edit")
            .Produces<TaskDefinition>()
            .Produces(422);
    }

    private static async Task<IResult> Handle(
        [FromBody] TaskYamlImport request,
        IValidator<TaskYamlImport> validator,
        IImportTaskYamlHandler handler,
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
