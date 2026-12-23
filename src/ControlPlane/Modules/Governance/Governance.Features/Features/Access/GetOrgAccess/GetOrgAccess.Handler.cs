using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IGetOrgAccessHandler : IHandler
{
    Task<Result<ConsoleOrganizationAccess>> HandleAsync(
        bool admin,
        CancellationToken cancellationToken);
}

internal sealed class GetOrgAccessHandler(GovernanceDbContext context) : IGetOrgAccessHandler
{
    public async Task<Result<ConsoleOrganizationAccess>> HandleAsync(
        bool admin,
        CancellationToken cancellationToken)
    {
        var entry = await context.Set<OrganizationsRow>().AsNoTracking()
            .Select(row => new DirectoryEntry(row.Org, row.Name, row.CreatedAt))
            .SingleOrDefaultAsync(cancellationToken);
        return entry is null
            ? Result<ConsoleOrganizationAccess>.Failure(GovernanceErrors.Missing)
            : Result<ConsoleOrganizationAccess>.Success(new(entry, admin));
    }
}
