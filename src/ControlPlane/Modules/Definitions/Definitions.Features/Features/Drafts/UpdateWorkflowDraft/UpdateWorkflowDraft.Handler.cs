using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Contracts.Definitions;
using WionAgent.ControlPlane.Definitions.Domain;
using WionAgent.Persistence.PostgreSql.Writes;

namespace WionAgent.ControlPlane.Definitions.Features;

internal interface IUpdateWorkflowDraftHandler : IHandler
{
    Task<Result<DraftRevision>> HandleAsync(
        WorkflowDraftWrite request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class UpdateWorkflowDraftHandler(
    ControlWriteDbContext context,
    ProjectScope scope) : IUpdateWorkflowDraftHandler
{
    public async Task<Result<DraftRevision>> HandleAsync(
        WorkflowDraftWrite request,
        string actor,
        CancellationToken cancellationToken)
    {
        var workflow = request.Definition?.Workflow;
        if (workflow is null)
        {
            return Result<DraftRevision>.Failure(DraftErrors.Invalid);
        }

        var content = new DraftContent(
            "workflow",
            workflow.Name,
            JsonSerializer.Serialize(request.Definition, DraftJson.Options));
        var shape = Draft.ValidateWrite(request.Id, request.ExpectedRevision, content);
        if (!shape.IsSuccess)
        {
            return Result<DraftRevision>.Failure(shape.Error!);
        }

        var validation = DraftGraph.ValidateReferences(workflow);
        if (!validation.IsSuccess)
        {
            return Result<DraftRevision>.Failure(validation.Error!);
        }

        if (request.ExpectedRevision == 0)
        {
            return await context.CreateAsync(scope, request.Id, content, actor, cancellationToken);
        }

        var row = await context.Drafts
            .AsTracking()
            .SingleOrDefaultAsync(draft => draft.Id == request.Id, cancellationToken);

        return await context.ReplaceAsync(row, content, request.ExpectedRevision, actor, cancellationToken);
    }
}
