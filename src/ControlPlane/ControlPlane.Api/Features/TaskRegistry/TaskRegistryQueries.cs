using Microsoft.EntityFrameworkCore;

namespace WionAgent.ControlPlane.Api;

internal sealed class TaskRegistryQueries(ControlDatabase db)
{
    public async Task<IResult> ListAsync(Guid? taskId, int limit, int offset, CancellationToken ct)
    {
        if (limit is < 1 or > 100 || offset is < 0 or > 10_000) return ApiResults.Invalid();
        var filter = taskId ?? Guid.Empty;
        var values = await db.ReadAsync((context, token) => context.Database.SqlQuery<TaskVersionInfo>($"""
            SELECT t.task_id AS "TaskId",t.capability_version AS "VersionId",k.digest AS "Digest",
                k.name || '@' || k.version::text AS "Reference",t.kind AS "Kind",p.enabled AS "Enabled",p.revision AS "PermissionRevision"
            FROM execution.task_versions t
            JOIN execution.definition_keys k ON (t.org,t.project,t.capability_version)=(k.org,k.project,k.version_id) AND k.kind='capability'
            JOIN execution.task_permissions p ON (p.org,p.project,p.capability_version)=(t.org,t.project,t.capability_version)
            WHERE t.org={db.Scope.OrganizationId} AND t.project={db.Scope.ProjectId}
                AND ({filter}='00000000-0000-0000-0000-000000000000'::uuid OR t.task_id={filter})
            UNION ALL
            SELECT t.id AS "TaskId",t.capability_version AS "VersionId",t.digest AS "Digest",
                t.capability_json::jsonb->>'Reference' AS "Reference",'mcp' AS "Kind",p.enabled AS "Enabled",p.revision AS "PermissionRevision"
            FROM execution.mcp_tools t JOIN execution.tool_permissions p ON (t.org,t.project,t.id)=(p.org,p.project,p.tool_id)
            WHERE t.org={db.Scope.OrganizationId} AND t.project={db.Scope.ProjectId}
                AND ({filter}='00000000-0000-0000-0000-000000000000'::uuid OR t.id={filter})
            ORDER BY "Reference","VersionId" LIMIT {limit} OFFSET {offset}
            """).ToArrayAsync(token), ct);
        return Results.Ok(values);
    }
}
