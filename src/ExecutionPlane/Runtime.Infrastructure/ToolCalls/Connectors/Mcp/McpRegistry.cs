using System.Text;
using System.Text.Json;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Definitions;
using WionAgent.Runtime.Tools;

namespace WionAgent.Runtime.Infrastructure;

public static class McpRegistry
{
    public const string Handler = McpToolBinding.Handler;
    public static string HandlerFor(Guid id) => $"{Handler}.{id:N}";
    public static bool IsHandler(string? handler) => McpToolBinding.IsHandler(handler);
    public static string DispatchKey(string handler) => McpToolBinding.DispatchKey(handler);
    public static byte[] Aad(ProjectScope scope, Guid connection, long revision, string keyId) =>
        Encoding.UTF8.GetBytes($"wion:mcp:{scope.OrganizationId:N}:{scope.ProjectId:N}:{connection:N}:{revision}:{keyId}");
    public static byte[] RefreshAad(ProjectScope scope, Guid connection, long revision, long generation, string keyId) =>
        Encoding.UTF8.GetBytes($"wion:mcp-refresh:{scope.OrganizationId:N}:{scope.ProjectId:N}:{connection:N}:{revision}:{generation}:{keyId}");

    // Exact URI, not merely host or suffix. This is an operator-managed egress list.
    public static Uri? TrustedEndpoint(string value, bool token = false)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != "https" && !(uri.Scheme == "http" && (uri.IsLoopback || (uri.Host is "connector-demo" or "erp-demo" or "identity-api") && uri.Port == 8080) && !ProductionConfiguration.Enabled &&
            Environment.GetEnvironmentVariable("WION_MCP_ALLOW_LOOPBACK_HTTP") == "true")) ||
            uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 || uri.Query.Length != 0)
            return null;
        var allow = Environment.GetEnvironmentVariable(token ? "WION_MCP_TOKEN_ENDPOINTS" : "WION_MCP_ENDPOINTS") ?? "";
        return allow.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Contains(uri.AbsoluteUri, StringComparer.Ordinal) ? uri : null;
    }

    public static bool TrustedTokenPair(string endpoint, string tokenEndpoint) =>
        (Environment.GetEnvironmentVariable("WION_MCP_CLIENT_CREDENTIAL_ROUTES") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Contains(string.Join('|', endpoint, tokenEndpoint), StringComparer.Ordinal);

    public static bool TrustedOAuthRoute(string endpoint, string token, string authorization, string redirect) =>
        (Environment.GetEnvironmentVariable("WION_MCP_OAUTH_ROUTES") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Contains(string.Join('|', endpoint, token, authorization, redirect), StringComparer.Ordinal);

    public static async Task<CapabilityDefinition[]> ReadCapabilitiesAsync(NpgsqlConnection c, NpgsqlTransaction tx,
        ProjectScope scope, string[] references, CancellationToken ct)
    {
        if (references.Length == 0)
            return [];
        await using var cmd = Db.Command(c, tx, scope, Guid.Empty, """
            SELECT t.capability_json,t.digest,t.capability_version FROM execution.mcp_tools t
            JOIN execution.tool_permissions p ON (p.org,p.project,p.tool_id)=(t.org,t.project,t.id)
            JOIN execution.mcp_connections x ON (x.org,x.project,x.id)=(t.org,t.project,t.connection_id)
            WHERE t.org=@org AND t.project=@project AND p.enabled AND x.enabled
              AND t.capability_json::jsonb->>'Reference'=ANY(@references)
              AND x.auth_mode IN ('bearer','client_credentials')
              AND (x.expires_at IS NULL OR x.expires_at>statement_timestamp() OR x.oauth_refresh IS NOT NULL)
            ORDER BY t.id LIMIT 101
            """, ("references", references));
        await using var row = await cmd.ExecuteReaderAsync(ct);
        List<CapabilityDefinition> result = [];
        while (await row.ReadAsync(ct))
        {
            var raw = row.GetString(0);
            var cap = JsonSerializer.Deserialize<CapabilityDefinition>(raw);
            if (cap is null || !IsHandler(cap.HandlerKey) || !cap.ReadOnly || cap.Kind != "tool" ||
                DefinitionContent.Pin(cap) != (row.GetGuid(2), row.GetString(1)) ||
                DefinitionContent.Encode(cap) != raw)
                throw new InvalidDataException("Invalid MCP tool pin.");
            result.Add(cap);
        }
        if (result.Count > 100)
            throw new InvalidDataException("MCP registry authoring bound exceeded.");
        return result.ToArray();
    }

    internal static async Task<bool> AllowsDispatchAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ProjectScope scope,
        Guid version,
        McpDispatchPin pin,
        CancellationToken ct)
    {
        await using var cmd = Db.Command(connection, transaction, scope, Guid.Empty, """
            SELECT EXISTS(
                SELECT 1 FROM execution.mcp_tools t
                JOIN execution.tool_permissions p ON (p.org,p.project,p.tool_id)=(t.org,t.project,t.id)
                JOIN execution.mcp_connections x ON (x.org,x.project,x.id)=(t.org,t.project,t.connection_id)
                WHERE t.org=@org AND t.project=@project AND t.id=@tool AND t.capability_version=@version
                    AND x.id=@connection AND x.auth_mode=@mode AND x.revision=@revision
                    AND p.enabled AND x.enabled AND x.key_id IS NOT NULL AND x.encrypted IS NOT NULL
                    AND (x.expires_at IS NULL OR x.expires_at>statement_timestamp() OR x.oauth_refresh IS NOT NULL))
            """,
            ("tool", pin.ToolId),
            ("version", version),
            ("connection", pin.Binding.ConnectionId),
            ("mode", pin.Binding.AuthMode),
            ("revision", pin.Revision));
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    internal static async Task<bool> AllowsAsync(NpgsqlConnection c, NpgsqlTransaction tx, ProjectScope scope,
        Guid version, string handler, CancellationToken ct)
    {
        await using var cmd = Db.Command(c, tx, scope, Guid.Empty, """
            SELECT t.capability_version FROM execution.mcp_tools t
            JOIN execution.tool_permissions p ON (p.org,p.project,p.tool_id)=(t.org,t.project,t.id)
            JOIN execution.mcp_connections x ON (x.org,x.project,x.id)=(t.org,t.project,t.connection_id)
            WHERE t.org=@org AND t.project=@project AND t.capability_version=@version
              AND t.capability_json::jsonb->>'HandlerKey'=@handler
              AND t.capability_json::jsonb->'Mcp'->>'AuthMode'=x.auth_mode
              AND (t.capability_json::jsonb->'Mcp'->>'ConnectionId')::uuid=x.id AND p.enabled AND x.enabled
              AND x.auth_mode IN ('bearer','client_credentials')
              AND (x.expires_at IS NULL OR x.expires_at>statement_timestamp() OR x.oauth_refresh IS NOT NULL)
            """, ("version", version), ("handler", handler));
        return await cmd.ExecuteScalarAsync(ct) is Guid;
    }
}
