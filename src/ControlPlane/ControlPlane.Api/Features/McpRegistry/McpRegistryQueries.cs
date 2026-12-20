using Microsoft.EntityFrameworkCore;

namespace WionAgent.ControlPlane.Api;

internal sealed class McpRegistryQueries(ControlDatabase db)
{
    internal async Task<IResult> ServersAsync(CancellationToken ct) => Results.Ok(await db.ReadAsync((context, token) =>
        context.Database.SqlQuery<McpServerInfo>($"""
            SELECT id AS "Id",name AS "Name",server_kind AS "Kind",endpoint AS "Endpoint",token_endpoint AS "TokenEndpoint",
                audience AS "Audience",scopes AS "Scopes"
            FROM execution.mcp_servers WHERE org={db.Scope.OrganizationId} AND project={db.Scope.ProjectId}
            ORDER BY id LIMIT 100
            """).ToListAsync(token), ct));

    internal async Task<IResult> ConnectionsAsync(CancellationToken ct) => Results.Ok(await db.ReadAsync((context, token) =>
        context.Database.SqlQuery<McpConnectionInfo>($"""
            SELECT id AS "Id",server_id AS "ServerId",auth_mode AS "Mode",enabled AS "Enabled",revision AS "Revision",expires_at AS "ExpiresAt"
            FROM execution.mcp_connections WHERE org={db.Scope.OrganizationId} AND project={db.Scope.ProjectId}
            ORDER BY id LIMIT 100
            """).ToListAsync(token), ct));

    internal async Task<IResult> ToolsAsync(CancellationToken ct) => Results.Ok(await db.ReadAsync((context, token) =>
        context.Database.SqlQuery<McpToolInfo>($"""
            SELECT t.id AS "Id",t.connection_id AS "ConnectionId",t.capability_version AS "CapabilityVersionId",
                t.capability_json::jsonb->>'Reference' AS "Reference",t.remote_name AS "RemoteName",
                t.description AS "Description",t.capability_json::jsonb->>'InputSchema' AS "InputSchema",
                t.capability_json::jsonb->>'OutputSchema' AS "OutputSchema",COALESCE(p.enabled,false) AS "Enabled",
                COALESCE(p.revision,0) AS "Revision"
            FROM execution.mcp_tools t LEFT JOIN execution.tool_permissions p
                ON (p.org,p.project,p.tool_id)=(t.org,t.project,t.id)
            WHERE t.org={db.Scope.OrganizationId} AND t.project={db.Scope.ProjectId} ORDER BY t.id LIMIT 100
            """).ToListAsync(token), ct));
}
