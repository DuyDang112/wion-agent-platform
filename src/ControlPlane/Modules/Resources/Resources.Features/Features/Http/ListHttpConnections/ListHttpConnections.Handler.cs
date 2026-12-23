using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Resources.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Resources.Features;

internal interface IListHttpConnectionsHandler : IHandler
{
    Task<Result<HttpConnectionSummary[]>> HandleAsync(
        int? offset,
        int? limit,
        CancellationToken cancellationToken);
}

internal sealed class ListHttpConnectionsHandler(ResourcesDbContext context) : IListHttpConnectionsHandler
{
    public async Task<Result<HttpConnectionSummary[]>> HandleAsync(
        int? offset,
        int? limit,
        CancellationToken cancellationToken)
    {
        if (offset is < 0 or > 10_000 || limit is < 1 or > 100)
        {
            return Result<HttpConnectionSummary[]>.Failure(ResourceErrors.Invalid);
        }

        var rows = await context.Set<HttpConnectionsRow>()
            .AsNoTracking()
            .OrderBy(row => row.Name)
            .ThenBy(row => row.Id)
            .Skip(offset ?? 0)
            .Take(limit ?? 100)
            .Select(row => new HttpConnectionSummary(
                row.Id,
                row.Name,
                row.Enabled,
                row.Revision,
                row.CredentialVersion != null))
            .ToArrayAsync(cancellationToken);

        return Result<HttpConnectionSummary[]>.Success(rows);
    }
}
