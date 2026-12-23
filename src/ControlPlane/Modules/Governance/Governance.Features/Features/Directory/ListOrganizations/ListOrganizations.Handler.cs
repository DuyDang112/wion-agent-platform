using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IListOrganizationsHandler : IHandler
{
    Task<Result<DirectoryEntry[]>> HandleAsync(
        int? offset,
        int? limit,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class ListOrganizationsHandler(GovernanceDbContext context) : IListOrganizationsHandler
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

        var rows = await context.ListOrganizationsAsync(actor, offset ?? 0, limit ?? 50, cancellationToken);
        var entries = rows.Select(row => new DirectoryEntry(row.Id, row.Name, row.CreatedAt)).ToArray();
        return Result<DirectoryEntry[]>.Success(entries);
    }
}
