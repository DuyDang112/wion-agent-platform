using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IGetProjectHandler : IHandler
{
    Task<Result<DirectoryEntry>> HandleAsync(
        CancellationToken cancellationToken);
}

internal sealed class GetProjectHandler(GovernanceDbContext context) : IGetProjectHandler
{
    public async Task<Result<DirectoryEntry>> HandleAsync(CancellationToken cancellationToken)
    {
        var row = await context.Set<ProjectDirectoryRow>()
            .AsNoTracking()
            .Select(row => new DirectoryEntry(row.Project, row.Name, row.CreatedAt))
            .SingleOrDefaultAsync(cancellationToken);
        return row is null
            ? Result<DirectoryEntry>.Failure(GovernanceErrors.Missing)
            : Result<DirectoryEntry>.Success(row);
    }
}
