using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Contracts.Definitions;
using WionAgent.ControlPlane.Definitions.Domain;
using WionAgent.Persistence.PostgreSql.Writes;

namespace WionAgent.ControlPlane.Definitions.Features;

internal interface ISaveTaskDraftHandler : IHandler
{
    Task<Result<DraftRevision>> HandleAsync(
        SaveTaskDraft request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class SaveTaskDraftHandler(
    ControlWriteDbContext context,
    ProjectScope scope,
    IDraftDefinitionChecks definitionChecks) : ISaveTaskDraftHandler
{
    public async Task<Result<DraftRevision>> HandleAsync(
        SaveTaskDraft request,
        string actor,
        CancellationToken cancellationToken)
    {
        var validation = await definitionChecks.CheckTaskAsync(request.Definition, cancellationToken);
        if (!validation.IsSuccess)
        {
            return Result<DraftRevision>.Failure(validation.Error!);
        }

        var content = new DraftContent(
            "task",
            request.Definition?.Name,
            JsonSerializer.Serialize(request.Definition, DraftJson.Options));
        var shape = Draft.ValidateWrite(request.Id, request.ExpectedRevision, content);
        if (!shape.IsSuccess)
        {
            return Result<DraftRevision>.Failure(shape.Error!);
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
