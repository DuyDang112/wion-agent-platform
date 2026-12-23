using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IListProjectAuditHandler : IHandler
{
    Task<Result<AuditEntry[]>> HandleAsync(
        int? offset,
        int? limit,
        CancellationToken cancellationToken);
}

internal sealed class ListProjectAuditHandler(GovernanceDbContext context) : IListProjectAuditHandler
{
    public async Task<Result<AuditEntry[]>> HandleAsync(
        int? offset,
        int? limit,
        CancellationToken cancellationToken)
    {
        if (!GovernanceRules.ValidPage(offset, limit))
        {
            return Result<AuditEntry[]>.Failure(GovernanceErrors.Invalid);
        }

        var rows = await context.Set<AuditRow>()
            .AsNoTracking()
            .OrderByDescending(row => row.CreatedAt)
            .ThenBy(row => row.Id)
            .Skip(offset ?? 0)
            .Take(limit ?? 50)
            .Select(row => new AuditEntry(row.Id, row.Actor, row.Action, row.TargetId, row.Revision, row.CreatedAt))
            .ToArrayAsync(cancellationToken);
        return Result<AuditEntry[]>.Success(rows);
    }
}
