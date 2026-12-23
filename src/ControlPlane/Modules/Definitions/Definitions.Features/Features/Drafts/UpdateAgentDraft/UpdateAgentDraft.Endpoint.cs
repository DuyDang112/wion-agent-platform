using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Definitions.Features;

public sealed record AgentDraftWrite(
    Guid Id,
    long ExpectedRevision,
    CapabilityDefinition Definition);

public sealed class UpdateAgentDraftEndpoint : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPut(RouteConsts.AgentDrafts, Handle)
            .WithTags("Drafts")
            .RequireAuthorization("edit")
            .Produces(201)
            .Produces(200)
            .ProducesProblem(409)
            .ProducesProblem(422);
    }

    private static async Task<IResult> Handle(
        [FromBody] AgentDraftWrite request,
        IValidator<AgentDraftWrite> validator,
        IUpdateAgentDraftHandler handler,
        ProjectScope scope,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return DraftResponse.Write(
                Result<DraftRevision>.Failure(DefinitionErrors.DeclarativeAgentRequired),
                request.ExpectedRevision,
                scope);
        }

        var result = await handler.HandleAsync(request, user.FindFirstValue("sub")!, cancellationToken);
        return DraftResponse.Write(result, request.ExpectedRevision, scope);
    }
}
