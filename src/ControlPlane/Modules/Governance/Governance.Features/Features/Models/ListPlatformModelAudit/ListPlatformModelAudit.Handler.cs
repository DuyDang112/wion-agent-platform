using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IListPlatformModelAuditHandler : IHandler
{
    Task<Result<PlatformModelAudit[]>> HandleAsync(
        int? offset,
        int? limit,
        CancellationToken cancellationToken);
}

internal sealed class ListPlatformModelAuditHandler(GovernanceDbContext context) : IListPlatformModelAuditHandler
{
    public async Task<Result<PlatformModelAudit[]>> HandleAsync(
        int? offset,
        int? limit,
        CancellationToken cancellationToken)
    {
        if (!GovernanceRules.ValidPage(offset, limit))
        {
            return Result<PlatformModelAudit[]>.Failure(GovernanceErrors.Invalid);
        }

        var rows = await context.Set<PlatformModelAuditRow>()
            .AsNoTracking()
            .OrderByDescending(row => row.Id)
            .Skip(offset ?? 0)
            .Take(limit ?? 50)
            .Select(row => new PlatformModelAudit(
                row.Id,
                row.Actor,
                row.Action,
                row.ModelVersion,
                row.Revision,
                row.CreatedAt))
            .ToArrayAsync(cancellationToken);
        return Result<PlatformModelAudit[]>.Success(rows);
    }
}
