using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;

namespace WionAgent.ControlPlane.Deployment.Features;

public sealed class ValidateDraftEndpoint : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes) => routes.MapGroup(RouteConsts.Drafts)
        .WithTags("Drafts")
        .MapPost("/{id:guid}/validate", Handle)
        .RequireAuthorization("edit")
        .Produces<CompilationPreview>().ProducesProblem(409).ProducesProblem(422);

    private static async Task<IResult> Handle(
        [FromRoute] Guid id,
        [FromBody] RevisionRequest request,
        IValidator<RevisionRequest> validator,
        IValidateDraftHandler handler,
        CancellationToken cancellationToken)
    {
        if (!(await validator.ValidateAsync(request, cancellationToken)).IsValid)
        {
            return DeploymentHttp.Invalid();
        }

        var result = await handler.HandleAsync(id, request, cancellationToken);
        return DeploymentHttp.From(result, Results.Ok);
    }
}
