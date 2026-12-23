using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IListRolesHandler : IHandler
{
    Task<Result<ProjectRole[]>> HandleAsync(
        int? offset,
        int? limit,
        CancellationToken cancellationToken);
}

internal sealed class ListRolesHandler(GovernanceDbContext context) : IListRolesHandler
{
    public async Task<Result<ProjectRole[]>> HandleAsync(
        int? offset,
        int? limit,
        CancellationToken cancellationToken)
    {
        if (!GovernanceRules.ValidPage(offset, limit))
        {
            return Result<ProjectRole[]>.Failure(GovernanceErrors.Invalid);
        }

        var rows = await context.Set<ProjectRolesRow>()
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Skip(offset ?? 0)
            .Take(limit ?? 50)
            .Select(row => new ProjectRole(row.Id, row.Name, row.Permissions, row.Revision))
            .ToArrayAsync(cancellationToken);
        return Result<ProjectRole[]>.Success(rows);
    }
}
