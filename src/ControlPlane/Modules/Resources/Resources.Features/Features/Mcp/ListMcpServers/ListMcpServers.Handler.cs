using Microsoft.EntityFrameworkCore;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Resources.Features;

internal interface IListMcpServersHandler : IHandler
{
    Task<Result<McpServerInfo[]>> HandleAsync(
        CancellationToken cancellationToken);
}

internal sealed class ListMcpServersHandler(ResourcesDbContext context) : IListMcpServersHandler
{
    public async Task<Result<McpServerInfo[]>> HandleAsync(CancellationToken cancellationToken)
    {
        var rows = await context.Set<McpServersRow>()
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .Take(100)
            .Select(row => new McpServerInfo(
                row.Id,
                row.Name,
                row.ServerKind,
                row.Endpoint,
                row.TokenEndpoint,
                row.Audience,
                row.Scopes,
                row.AuthorizationEndpoint,
                row.RedirectUri))
            .ToArrayAsync(cancellationToken);

        return Result<McpServerInfo[]>.Success(rows);
    }
}
