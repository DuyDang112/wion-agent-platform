using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Contracts.Definitions;
using WionAgent.ControlPlane.Definitions.Domain;
using WionAgent.Persistence.PostgreSql.Reads;

namespace WionAgent.ControlPlane.Definitions.Features;

internal interface IGetAgentDraftHandler : IHandler, IQueryHandler<Guid, DraftDetail>
{
}

internal sealed class GetAgentDraftHandler(ControlReadDbContext dbContext) : IGetAgentDraftHandler
{
    public async Task<Result<DraftDetail>> HandleAsync(
        Guid id,
        CancellationToken cancellationToken)
    {
        var draft = await dbContext.Scoped<DraftRow>()
            .AsNoTracking()
            .Where(row => row.Id == id)
            .Select(row => new
            {
                Draft = new DraftSummary(
                    row.Id,
                    row.Kind,
                    row.Name,
                    row.Revision,
                    row.Archived,
                    row.PublishedDeployment,
                    row.PublishedRevision,
                    row.UpdatedAt),
                row.Body
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (draft is null)
        {
            return Result<DraftDetail>.Failure(DraftErrors.NotFound);
        }

        return Result<DraftDetail>.Success(new DraftDetail(
            draft.Draft,
            JsonSerializer.Deserialize<JsonElement>(draft.Body)));
    }
}
