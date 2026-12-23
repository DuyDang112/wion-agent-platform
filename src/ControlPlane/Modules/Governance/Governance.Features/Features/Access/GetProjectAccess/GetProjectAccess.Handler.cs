using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IGetProjectAccessHandler : IHandler
{
    Task<Result<ConsoleProjectAccess>> HandleAsync(
        bool read,
        bool edit,
        bool publish,
        bool operate,
        bool admin,
        CancellationToken cancellationToken);
}

internal sealed class GetProjectAccessHandler(GovernanceDbContext context) : IGetProjectAccessHandler
{
    public async Task<Result<ConsoleProjectAccess>> HandleAsync(
        bool read,
        bool edit,
        bool publish,
        bool operate,
        bool admin,
        CancellationToken cancellationToken)
    {
        var entry = await context.Set<ProjectDirectoryRow>().AsNoTracking()
            .Select(row => new DirectoryEntry(row.Project, row.Name, row.CreatedAt))
            .SingleOrDefaultAsync(cancellationToken);
        return entry is null
            ? Result<ConsoleProjectAccess>.Failure(GovernanceErrors.Missing)
            : Result<ConsoleProjectAccess>.Success(new(entry, read, edit, publish, operate, admin));
    }
}
