using Microsoft.EntityFrameworkCore;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Contracts.Definitions;
using WionAgent.Persistence.PostgreSql.Reads;

namespace WionAgent.ControlPlane.Definitions.Features;

internal interface IListDraftsHandler : IHandler, IQueryHandler<ListDraftsRequest, DraftSummary[]>
{
}

internal sealed class ListDraftsHandler(ControlReadDbContext context) : IListDraftsHandler
{
    public async Task<Result<DraftSummary[]>> HandleAsync(
        ListDraftsRequest request,
        CancellationToken cancellationToken)
    {
        var drafts = await context.Scoped<DraftRow>()
            .AsNoTracking()
            .Where(row => !row.Archived && (request.Kind == null || row.Kind == request.Kind))
            .OrderByDescending(row => row.UpdatedAt)
            .ThenBy(row => row.Id)
            .Skip(request.Offset)
            .Take(request.Limit)
            .Select(row => new DraftSummary(
                row.Id,
                row.Kind,
                row.Name,
                row.Revision,
                row.Archived,
                row.PublishedDeployment,
                row.PublishedRevision,
                row.UpdatedAt))
            .ToArrayAsync(cancellationToken);

        return Result<DraftSummary[]>.Success(drafts);
    }
}
