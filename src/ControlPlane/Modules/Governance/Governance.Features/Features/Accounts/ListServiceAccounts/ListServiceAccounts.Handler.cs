using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IListServiceAccountsHandler : IHandler
{
    Task<Result<ServiceAccountInfo[]>> HandleAsync(
        int? offset,
        int? limit,
        CancellationToken cancellationToken);
}

internal sealed class ListServiceAccountsHandler(GovernanceDbContext context) : IListServiceAccountsHandler
{
    public async Task<Result<ServiceAccountInfo[]>> HandleAsync(
        int? offset,
        int? limit,
        CancellationToken cancellationToken)
    {
        if (!GovernanceRules.ValidPage(offset, limit))
        {
            return Result<ServiceAccountInfo[]>.Failure(GovernanceErrors.Invalid);
        }

        var rows = await context.Set<ServiceAccountsRow>()
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Skip(offset ?? 0)
            .Take(limit ?? 50)
            .Select(row => new ServiceAccountInfo(
                row.Id, row.Name, row.RoleId, row.Revision, row.Enabled, row.ExpiresAt))
            .ToArrayAsync(cancellationToken);
        return Result<ServiceAccountInfo[]>.Success(rows);
    }
}
