using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class ImportHttpConnectionYamlEndpoint : IResourceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPost(RouteConsts.HttpConnections + "/import-yaml", Handle)
            .WithTags("HTTP connections")
            .RequireAuthorization("project-admin")
            .Produces<HttpConnectionDefinition>()
            .Produces(422);
    }

    private static async Task<IResult> Handle(
        [FromBody] HttpConnectionYamlImport request,
        IValidator<HttpConnectionYamlImport> validator,
        IImportHttpConnectionYamlHandler handler,
        CancellationToken cancellationToken)
    {
        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return ResourceHttp.Invalid();
        }

        var result = await handler.HandleAsync(request, cancellationToken);
        return ResourceHttp.Map(result, ResourceHttp.Ok);
    }
}
