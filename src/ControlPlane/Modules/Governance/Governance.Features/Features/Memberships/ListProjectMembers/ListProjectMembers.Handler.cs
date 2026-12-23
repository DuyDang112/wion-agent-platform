using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IListProjectMembersHandler : IHandler
{
    Task<Result<MembershipEntry[]>> HandleAsync(
        int? offset,
        int? limit,
        CancellationToken cancellationToken);
}

internal sealed class ListProjectMembersHandler(GovernanceDbContext context) : IListProjectMembersHandler
{
    public async Task<Result<MembershipEntry[]>> HandleAsync(
        int? offset,
        int? limit,
        CancellationToken cancellationToken)
    {
        if (!GovernanceRules.ValidPage(offset, limit))
        {
            return Result<MembershipEntry[]>.Failure(GovernanceErrors.Invalid);
        }

        var rows = await context.Set<ProjectMembersRow>()
            .AsNoTracking()
            .OrderBy(row => row.Subject)
            .Skip(offset ?? 0)
            .Take(limit ?? 50)
            .Select(row => new MembershipEntry(row.Subject, row.Role))
            .ToArrayAsync(cancellationToken);
        return Result<MembershipEntry[]>.Success(rows);
    }
}
