using Microsoft.EntityFrameworkCore;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Reads;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Resources.Features;

internal interface IListMcpToolsHandler : IHandler
{
    Task<Result<McpToolInfo[]>> HandleAsync(
        CancellationToken cancellationToken);
}

internal sealed class ListMcpToolsHandler(ResourcesDbContext context) : IListMcpToolsHandler
{
    public async Task<Result<McpToolInfo[]>> HandleAsync(CancellationToken cancellationToken)
    {
        var query =
            from tool in context.Set<McpToolsRow>().AsNoTracking()
            join grant in context.Set<ToolPermissionsRow>().AsNoTracking() on tool.Id equals grant.ToolId into grants
            from grant in grants.DefaultIfEmpty()
            let jsonb = PostgresJsonText.ToJsonb(tool.CapabilityJson)
            orderby tool.Id
            select new McpToolInfo(
                tool.Id,
                tool.ConnectionId,
                tool.CapabilityVersion,
                PostgresJsonText.ReadProperty(jsonb, "Reference")!,
                tool.RemoteName,
                tool.Description,
                PostgresJsonText.ReadProperty(jsonb, "InputSchema")!,
                PostgresJsonText.ReadProperty(jsonb, "OutputSchema")!,
                grant != null && grant.Enabled,
                grant == null ? 0 : grant.Revision);

        var rows = await query.Take(100).ToArrayAsync(cancellationToken);
        return Result<McpToolInfo[]>.Success(rows);
    }
}
