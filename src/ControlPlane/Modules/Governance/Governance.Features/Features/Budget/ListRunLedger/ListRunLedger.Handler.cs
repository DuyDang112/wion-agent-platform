using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.Persistence.PostgreSql.Reads;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IListRunLedgerHandler : IHandler
{
    Task<Result<UsageLedgerEntry[]>> HandleAsync(
        Guid run,
        int? offset,
        int? limit,
        CancellationToken cancellationToken);
}

internal sealed class ListRunLedgerHandler(ControlReadDbContext context) : IListRunLedgerHandler
{
    public async Task<Result<UsageLedgerEntry[]>> HandleAsync(
        Guid run,
        int? offset,
        int? limit,
        CancellationToken cancellationToken)
    {
        if (!GovernanceRules.ValidPage(offset, limit))
        {
            return Result<UsageLedgerEntry[]>.Failure(GovernanceErrors.Invalid);
        }

        var rows = await context.Scoped<UsageRow>()
            .AsNoTracking()
            .Where(row => row.RunId == run)
            .OrderBy(row => row.CreatedAt)
            .ThenBy(row => row.CallId)
            .ThenBy(row => row.EventType)
            .Skip(offset ?? 0)
            .Take(limit ?? 50)
            .Select(row => new UsageLedgerEntry(
                row.CallId, row.EventType, row.ReservedDelta, row.SpentDelta, row.PriceVersion, row.CreatedAt))
            .ToArrayAsync(cancellationToken);
        return Result<UsageLedgerEntry[]>.Success(rows);
    }
}
