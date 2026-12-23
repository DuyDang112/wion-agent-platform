using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IListProjectsHandler : IHandler
{
    Task<Result<DirectoryEntry[]>> HandleAsync(
        int? offset,
        int? limit,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class ListProjectsHandler(GovernanceDbContext context) : IListProjectsHandler
{
    public async Task<Result<DirectoryEntry[]>> HandleAsync(
        int? offset,
        int? limit,
        string actor,
        CancellationToken cancellationToken)
    {
        if (!GovernanceRules.ValidPage(offset, limit))
        {
            return Result<DirectoryEntry[]>.Failure(GovernanceErrors.Invalid);
        }

        var admin = context.Set<OrgMembersRow>()
            .AsNoTracking()
            .Where(row => row.Subject == actor && row.Role == "admin");
        var memberships = context.Set<ProjectMembersRow>().AsNoTracking().Where(row => row.Subject == actor);
        var projects = await context.Set<ProjectDirectoryRow>()
            .AsNoTracking()
            .Where(row => admin.Any() || memberships.Any(member => member.Project == row.Project) ||
                GovernanceDbContext.HasCustomMembership(row.Org, row.Project, actor))
            .OrderBy(row => row.Project)
            .Skip(offset ?? 0)
            .Take(limit ?? 50)
            .Select(row => new DirectoryEntry(row.Project, row.Name, row.CreatedAt))
            .ToArrayAsync(cancellationToken);

        return Result<DirectoryEntry[]>.Success(projects);
    }
}
