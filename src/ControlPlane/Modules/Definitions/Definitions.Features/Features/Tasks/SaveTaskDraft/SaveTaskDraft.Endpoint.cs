using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.ControlPlane.Definitions.Domain;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Definitions.Features;

public sealed record SaveTaskDraft(
    Guid Id,
    long ExpectedRevision,
    TaskDefinition Definition);

public sealed class SaveTaskDraftEndpoint : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPost(RouteConsts.Tasks + "/drafts", Handle)
            .WithTags("Declarative tasks")
            .RequireAuthorization("edit")
            .Produces(200)
            .Produces(201)
            .Produces(409)
            .Produces(422);
    }

    private static async Task<IResult> Handle(
        [FromBody] SaveTaskDraft request,
        IValidator<SaveTaskDraft> validator,
        ISaveTaskDraftHandler handler,
        ProjectScope scope,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return ResultHttp.Map(Result<DraftRevision>.Failure(DraftErrors.Invalid));
        }

        var result = await handler.HandleAsync(request, user.FindFirstValue("sub")!, cancellationToken);
        return DraftResponse.Write(result, request.ExpectedRevision, scope);
    }
}
