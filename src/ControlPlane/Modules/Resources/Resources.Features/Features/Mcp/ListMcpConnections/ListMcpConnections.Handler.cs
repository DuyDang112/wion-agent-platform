using Microsoft.EntityFrameworkCore;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Resources.Features;

internal interface IListMcpConnectionsHandler : IHandler
{
    Task<Result<McpConnectionInfo[]>> HandleAsync(
        CancellationToken cancellationToken);
}

internal sealed class ListMcpConnectionsHandler(ResourcesDbContext context) : IListMcpConnectionsHandler
{
    public async Task<Result<McpConnectionInfo[]>> HandleAsync(CancellationToken cancellationToken)
    {
        var rows = await context.Set<McpConnectionsRow>()
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Take(100)
            .Select(row => new McpConnectionInfo(
                row.Id, row.ServerId, row.AuthMode, row.Enabled, row.Revision, row.ExpiresAt))
            .ToArrayAsync(cancellationToken);

        return Result<McpConnectionInfo[]>.Success(rows);
    }
}
