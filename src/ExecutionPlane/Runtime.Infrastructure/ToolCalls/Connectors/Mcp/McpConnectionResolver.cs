using WionAgent.BuildingBlocks.Domain;
using System.Text.Json;
using Npgsql;
using WionAgent.Runtime.Tools;

namespace WionAgent.Runtime.Infrastructure;

public sealed record McpConnectionRoute(ConnectorRoute Route, string Mode, string ClientId,
    string? Secret, Uri? TokenEndpoint, string Audience, string Scopes, ProjectScope Scope, long Revision, bool Internal,
    Guid ConnectionId, bool Refreshable, McpDiscoveredTool? ExpectedTool = null)
{
    public override string ToString() => "MCP connection [secret redacted]";
}

internal sealed class McpConnectionResolver(NpgsqlDataSource db, ProviderCredentialVault vault, RunActivityAuthorizer authority)
{
    internal Task<NpgsqlConnection> OpenAsync(ProjectScope scope, CancellationToken ct) => Db.OpenAsync(db, scope, ct);

    internal async Task<McpConnectionRoute?> ResolveAsync(ToolInvocation invocation, CancellationToken ct)
    {
        var scope = invocation.Scope.Project;
        await using var c = await Db.OpenAsync(db, scope, ct);
        if (!await authority.CheckDbAsync(c, null, invocation.Scope, ct))
        {
            return null;
        }

        await using var cmd = Db.Command(c, null, scope, Guid.Empty, """
            SELECT t.id,t.remote_name,s.endpoint,x.id,x.auth_mode,x.client_id,x.revision,x.key_id,x.encrypted,
                s.token_endpoint,s.audience,s.scopes,COALESCE(p.enabled,false) AND x.enabled AND
                (x.expires_at IS NULL OR x.expires_at>statement_timestamp() OR x.oauth_refresh IS NOT NULL),
                s.server_kind,x.oauth_refresh IS NOT NULL,s.authorization_endpoint,s.redirect_uri,
                coalesce((t.capability_json::jsonb->'Mcp'->>'VerifyRemoteSchema')::boolean,false),
                t.capability_json::jsonb->>'InputSchema',t.capability_json::jsonb->>'OutputSchema'
            FROM execution.mcp_tools t
            LEFT JOIN execution.tool_permissions p ON (p.org,p.project,p.tool_id)=(t.org,t.project,t.id)
            JOIN execution.mcp_connections x ON (x.org,x.project,x.id)=(t.org,t.project,t.connection_id)
            JOIN execution.mcp_servers s ON (s.org,s.project,s.id)=(x.org,x.project,x.server_id)
            WHERE t.org=@org AND t.project=@project AND t.capability_version=@version
              AND t.capability_json::jsonb->'Mcp'->>'AuthMode'=x.auth_mode
              AND (t.capability_json::jsonb->'Mcp'->>'ConnectionId')::uuid=x.id
            """, ("version", invocation.Version));
        await using var row = await cmd.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct))
            return null;
        var endpoint = McpRegistry.TrustedEndpoint(row.GetString(2));
        var mode = row.GetString(4);
        var tokenEndpoint = McpRegistry.TrustedEndpoint(row.GetString(9), token: true);
        var allowed = row.GetBoolean(12) && endpoint is not null && (mode is "bearer" or "client_credentials");
        if (mode == "client_credentials" && (tokenEndpoint is null || !McpRegistry.TrustedTokenPair(row.GetString(2), row.GetString(9))))
            allowed = false;
        var refreshable = row.GetBoolean(14);
        if (refreshable && (mode != "bearer" || tokenEndpoint is null ||
            !McpRegistry.TrustedOAuthRoute(row.GetString(2), row.GetString(9), row.GetString(15), row.GetString(16))))
            allowed = false;
        var secret = !allowed || row.IsDBNull(8) ? null :
            vault.DecryptBound(McpRegistry.Aad(scope, row.GetGuid(3), row.GetInt64(6), row.GetString(7)),
                row.GetString(7), row.GetFieldValue<byte[]>(8));
        // Existing receipts remain replayable after a live permission or credential is revoked.
        return new(new ConnectorRoute(McpRegistry.HandlerFor(row.GetGuid(0)), secret is null ? null : endpoint, false, row.GetString(1)),
            mode, row.GetString(5), secret, tokenEndpoint, row.GetString(10), row.GetString(11), scope,
            row.GetInt64(6), row.GetString(13) == "internal", row.GetGuid(3), refreshable,
            row.GetBoolean(17) ? new(row.GetString(1), null, row.GetString(18), row.GetString(19)) : null);
    }
}

public sealed class McpClientCredentialsTokenClient(HttpClient http) : IDisposable
{
    public void Dispose() => http.Dispose();

    public async Task<string?> AcquireAsync(McpConnectionRoute route, CancellationToken ct)
    {
        if (route.Mode == "bearer")
            return route.Secret;
        if (route.Mode != "client_credentials" || route.TokenEndpoint is null || route.Secret is null)
            return null;
        var token = await AcquireBearerAsync(route.TokenEndpoint, route.ClientId, route.Secret, route.Scopes, null, ct);
        return token is not null && (!route.Internal || InternalClaimsMatch(token, route)) ? token : null;
    }

    internal async Task<string?> AcquireBearerAsync(Uri endpoint, string clientId, string secret, string scopes,
        string? resource, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, endpoint);
        // RFC6749 client_secret_post; identity client explicitly allows this method.
        var fields = new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = clientId,
            ["client_secret"] = secret,
            ["scope"] = scopes
        };
        if (resource is not null)
            fields["resource"] = resource;
        message.Content = new FormUrlEncodedContent(fields);
        using var response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > 16_384)
            return null;
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new byte[16_385];
        var read = await stream.ReadAtLeastAsync(buffer, buffer.Length, false, ct);
        if (read > 16_384)
            return null;
        using var doc = JsonDocument.Parse(buffer.AsMemory(0, read));
        return doc.RootElement.TryGetProperty("token_type", out var t) &&
            string.Equals(t.GetString(), "Bearer", StringComparison.OrdinalIgnoreCase) &&
            doc.RootElement.TryGetProperty("access_token", out var a) &&
            a.GetString() is { Length: >= 1 and <= 8192 } token && token.All(c => c > 32 && c < 127) ? token : null;
    }
    // This is a binding sanity check of the token acquired from the trusted HTTPS token endpoint,
    // not signature validation. The internal MCP resource server MUST validate issuer/signature/audience.
    private static bool InternalClaimsMatch(string token, McpConnectionRoute route)
    {
        var parts = token.Split('.');
        if (parts.Length != 3 || string.IsNullOrWhiteSpace(route.Audience))
            return false;
        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight((payload.Length + 3) / 4 * 4, '=');
            using var document = JsonDocument.Parse(Convert.FromBase64String(payload));
            var root = document.RootElement;
            if (!root.TryGetProperty("aud", out var aud))
                return false;
            var audienceOk = aud.ValueKind == JsonValueKind.String && aud.GetString() == route.Audience ||
                aud.ValueKind == JsonValueKind.Array && aud.GetArrayLength() == 1 && aud[0].GetString() == route.Audience;
            return audienceOk && root.TryGetProperty("org", out var org) &&
                Guid.TryParse(org.GetString(), out var orgId) && orgId == route.Scope.OrganizationId &&
                root.TryGetProperty("project", out var project) && Guid.TryParse(project.GetString(), out var projectId) &&
                projectId == route.Scope.ProjectId && root.TryGetProperty("exp", out var expiry) &&
                expiry.TryGetInt64(out var exp) && exp > DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 5 &&
                root.TryGetProperty("scope", out var scopes) && scopes.ValueKind == JsonValueKind.String &&
                route.Scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(
                    scope => scopes.GetString()!.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(scope, StringComparer.Ordinal));
        }
        catch (Exception ex) when (ex is FormatException or JsonException or InvalidOperationException) { return false; }
    }

}
