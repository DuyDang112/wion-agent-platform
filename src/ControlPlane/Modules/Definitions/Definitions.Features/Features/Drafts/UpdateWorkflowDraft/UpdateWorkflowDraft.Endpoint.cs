using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.ControlPlane.Contracts.Definitions;
using WionAgent.ControlPlane.Definitions.Domain;

namespace WionAgent.ControlPlane.Definitions.Features;

public sealed record WorkflowDraftWrite(
    Guid Id,
    long ExpectedRevision,
    AuthoringRequest Definition);

public sealed class UpdateWorkflowDraftEndpoint : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPut(RouteConsts.WorkflowDrafts, Handle)
            .WithTags("Drafts")
            .RequireAuthorization("edit")
            .Produces(201)
            .Produces(200)
            .ProducesProblem(409)
            .ProducesProblem(422);
    }

    private static async Task<IResult> Handle(
        [FromBody] WorkflowDraftWrite request,
        IValidator<WorkflowDraftWrite> validator,
        IUpdateWorkflowDraftHandler handler,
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
