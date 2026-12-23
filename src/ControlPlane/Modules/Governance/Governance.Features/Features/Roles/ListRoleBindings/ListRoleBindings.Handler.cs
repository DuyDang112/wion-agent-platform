using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IListRoleBindingsHandler : IHandler
{
    Task<Result<RoleBinding[]>> HandleAsync(
        int? offset,
        int? limit,
        CancellationToken cancellationToken);
}

internal sealed class ListRoleBindingsHandler(GovernanceDbContext context) : IListRoleBindingsHandler
{
    public async Task<Result<RoleBinding[]>> HandleAsync(
        int? offset,
        int? limit,
        CancellationToken cancellationToken)
    {
        if (!GovernanceRules.ValidPage(offset, limit))
        {
            return Result<RoleBinding[]>.Failure(GovernanceErrors.Invalid);
        }

        var rows = await context.Set<RoleBindingsRow>()
            .AsNoTracking()
            .OrderBy(row => row.Subject)
            .Skip(offset ?? 0)
            .Take(limit ?? 50)
            .Select(row => new RoleBinding(row.Subject, row.RoleId))
            .ToArrayAsync(cancellationToken);
        return Result<RoleBinding[]>.Success(rows);
    }
}
