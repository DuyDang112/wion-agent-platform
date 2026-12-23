using Microsoft.EntityFrameworkCore;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Definitions.Domain;
using WionAgent.Persistence.PostgreSql.Writes;

namespace WionAgent.ControlPlane.Definitions.Features;

internal interface IArchiveDraftHandler : IHandler
{
    Task<Result<DraftRevision>> HandleAsync(
        ArchiveDraftRequest request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class ArchiveDraftHandler(ControlWriteDbContext context) : IArchiveDraftHandler
{
    public async Task<Result<DraftRevision>> HandleAsync(
        ArchiveDraftRequest request,
        string actor,
        CancellationToken cancellationToken)
    {
        var row = await context.Drafts
            .AsTracking()
            .SingleOrDefaultAsync(draft => draft.Id == request.Id, cancellationToken);
        if (row is null)
        {
            return Result<DraftRevision>.Failure(DraftErrors.Conflict);
        }

        var draft = row.ToDomain();
        var archived = draft.Archive(request.ExpectedRevision);
        if (!archived.IsSuccess)
        {
            return Result<DraftRevision>.Failure(archived.Error!);
        }

        row.Archived = draft.Archived;
        row.Revision = draft.Revision;
        row.UpdatedAt = await context.ReadDraftTimestampAsync(cancellationToken);

        return await context.CommitDraftAsync(row, actor, "draft.archived", cancellationToken);
    }
}
