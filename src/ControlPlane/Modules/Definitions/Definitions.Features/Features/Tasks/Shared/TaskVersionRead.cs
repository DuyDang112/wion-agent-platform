using Microsoft.EntityFrameworkCore;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Persistence.PostgreSql.Reads;

namespace WionAgent.ControlPlane.Definitions.Features;

internal static class TaskVersionRead
{
    internal static async Task<Result<TaskVersionInfo[]>> ListTaskVersionsAsync(
        this ControlReadDbContext context,
        Guid taskId,
        int limit,
        int offset,
        CancellationToken cancellationToken)
    {
        var tasks =
            from task in context.Scoped<TaskCatalogVersionRow>().AsNoTracking()
            join key in context.Scoped<DefinitionKeyReadRow>().Where(key => key.Kind == "capability")
                on task.CapabilityVersion equals key.VersionId
            join permission in context.Scoped<TaskPermissionReadRow>()
                on task.CapabilityVersion equals permission.CapabilityVersion
            where taskId == Guid.Empty || task.TaskId == taskId
            select new
            {
                task.TaskId,
                VersionId = task.CapabilityVersion,
                key.Digest,
                Reference = (string?)(key.Name + "@" + key.Version.ToString()),
                task.Kind,
                permission.Enabled,
                PermissionRevision = permission.Revision
            };
        var tools =
            from tool in context.Scoped<McpToolVersionReadRow>().AsNoTracking()
            join permission in context.Scoped<ToolPermissionReadRow>() on tool.Id equals permission.ToolId
            where taskId == Guid.Empty || tool.Id == taskId
            select new
            {
                TaskId = tool.Id,
                VersionId = tool.CapabilityVersion,
                tool.Digest,
                Reference = PostgresJsonText.ReadProperty(PostgresJsonText.ToJsonb(tool.CapabilityJson), "Reference"),
                Kind = "mcp",
                permission.Enabled,
                PermissionRevision = permission.Revision
            };

        var versions = await tasks.Concat(tools)
            .OrderBy(row => row.Reference)
            .ThenBy(row => row.VersionId)
            .ThenBy(row => row.TaskId)
            .ThenBy(row => row.Kind)
            .Skip(offset)
            .Take(limit)
            .Select(row => new TaskVersionInfo(
                row.TaskId,
                row.VersionId,
                row.Digest,
                row.Reference!,
                row.Kind,
                row.Enabled,
                row.PermissionRevision))
            .ToArrayAsync(cancellationToken);

        return Result<TaskVersionInfo[]>.Success(versions);
    }
}
