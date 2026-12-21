using Npgsql;
using NpgsqlTypes;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Api;

internal sealed class McpRegistryService(ControlDatabase db, ProviderCredentialVault vault)
{
    private static bool ValidText(string? value, int max) =>
        value is { Length: > 0 } && value.Length <= max && !value.Any(char.IsControl);
    private static bool ValidKey(string? key) =>
        key is { Length: >= 1 and <= 64 } && key[0] is >= 'a' and <= 'z' &&
        key.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '.');

    internal async Task<IResult> RegisterServerAsync(RegisterMcpServer request, string actor, CancellationToken ct)
    {
        if (request.Id == Guid.Empty || !ValidText(request.Name, 128) || request.Kind is not ("internal" or "external") ||
            McpRegistry.TrustedEndpoint(request.Endpoint) is not { } endpoint ||
            request.TokenEndpoint is not null && McpRegistry.TrustedEndpoint(request.TokenEndpoint, true) is null ||
            request.Kind == "internal" && request.TokenEndpoint is not null &&
                (!McpRegistry.TrustedTokenPair(endpoint.AbsoluteUri, request.TokenEndpoint) ||
                    string.IsNullOrWhiteSpace(request.Audience) || string.IsNullOrWhiteSpace(request.Scopes)) ||
            request.Audience is { Length: > 512 } || request.Scopes is { Length: > 512 } ||
            request.AuthorizationEndpoint is not null && !McpOAuthEndpoints.AllowedAuthorization(request.AuthorizationEndpoint) ||
            request.RedirectUri is not null && !McpOAuthEndpoints.AllowedRedirect(request.RedirectUri))
            return ApiResults.Invalid();
        return await WriteAsync(actor, "mcp.server.registered", request.Id, async (c, tx) =>
            await DirectorySql.ExecuteAsync(c, tx, """
                INSERT INTO execution.mcp_servers(org,project,id,name,endpoint,server_kind,token_endpoint,audience,scopes,authorization_endpoint,redirect_uri)
                VALUES(@org,@project,@id,@name,@endpoint,@kind,@token,@audience,@scopes,@authorization,@redirect)
                ON CONFLICT DO NOTHING
                """, ct, ("org", db.Scope.OrganizationId), ("project", db.Scope.ProjectId), ("id", request.Id),
                ("name", request.Name), ("endpoint", endpoint.AbsoluteUri), ("kind", request.Kind), ("token", request.TokenEndpoint ?? ""),
                ("audience", request.Audience ?? ""), ("scopes", request.Scopes ?? ""),
                ("authorization", request.AuthorizationEndpoint ?? ""), ("redirect", request.RedirectUri ?? "")), ct);
    }

    internal async Task<IResult> SetConnectionAsync(Guid id, SetMcpConnection request, string actor, CancellationToken ct,
        McpRefreshCredential? refresh = null)
    {
        if (id == Guid.Empty || request.ServerId == Guid.Empty || request.ExpectedRevision is < 0 or long.MaxValue ||
            request.AuthMode is not ("bearer" or "client_credentials" or "token_exchange") ||
            request.AuthMode == "token_exchange" && request.Enabled ||
            request.AuthMode == "client_credentials" && !ValidText(request.ClientId, 256) ||
            request.AuthMode == "bearer" && request.ClientId is { Length: > 0 } ||
            request.Enabled != (request.Secret is not null) ||
            request.Secret is { } secret && (!ValidText(secret, 4096) || secret.Any(c => c <= 32 || c >= 127)) ||
            request.ExpiresAt is { } expiry && expiry <= DateTimeOffset.UtcNow)
            return ApiResults.Invalid();
        if (request.Secret is not null && !vault.Available) return ApiResults.Error("credential_key_unavailable", 503);
        var next = request.ExpectedRevision + 1;
        var encrypted = request.Secret is null ? null : vault.EncryptBound(
            McpRegistry.Aad(db.Scope, id, next, vault.KeyId), request.Secret);
        var refreshBody = refresh is null ? null : System.Text.Json.JsonSerializer.Serialize(refresh);
        if (refreshBody is not null && System.Text.Encoding.UTF8.GetByteCount(refreshBody) > 4096) return ApiResults.Invalid();
        var encryptedRefresh = refreshBody is null ? null :
            vault.EncryptBound(McpRegistry.RefreshAad(db.Scope, id, next, 0, vault.KeyId), refreshBody);
        return await WriteAsync(actor, "mcp.connection.changed", id, async (c, tx) =>
        {
            var sql = request.ExpectedRevision == 0 ? """
                INSERT INTO execution.mcp_connections(org,project,id,server_id,auth_mode,client_id,key_id,encrypted,expires_at,enabled,revision)
                SELECT @org,@project,@id,@server,@mode,@client,@key,@body,@expires,@enabled,@next
                WHERE EXISTS(SELECT 1 FROM execution.mcp_servers WHERE org=@org AND project=@project AND id=@server
                    AND (@mode<>'client_credentials' OR token_endpoint<>''))
                ON CONFLICT DO NOTHING
                """ : """
                UPDATE execution.mcp_connections SET key_id=@key,encrypted=@body,expires_at=@expires,enabled=@enabled,revision=@next,
                    oauth_refresh=@refresh,refresh_generation=0,refresh_claimed=false
                WHERE org=@org AND project=@project AND id=@id AND server_id=@server AND auth_mode=@mode
                  AND client_id=@client AND revision=@expected
                """;
            await using var cmd = db.Command(c, tx, sql, ("id", id), ("server", request.ServerId), ("mode", request.AuthMode),
                ("client", request.ClientId ?? ""), ("key", vault.KeyId), ("enabled", request.Enabled),
                ("next", next), ("expected", request.ExpectedRevision));
            cmd.Parameters.Add("body", NpgsqlDbType.Bytea).Value = (object?)encrypted ?? DBNull.Value;
            cmd.Parameters.Add("refresh", NpgsqlDbType.Bytea).Value = (object?)encryptedRefresh ?? DBNull.Value;
            cmd.Parameters.Add("expires", NpgsqlDbType.TimestampTz).Value = (object?)request.ExpiresAt?.ToUniversalTime() ?? DBNull.Value;
            return await cmd.ExecuteNonQueryAsync(ct);
        }, ct);
    }

    internal async Task<IResult> RegisterToolAsync(RegisterMcpTool request, string actor, CancellationToken ct, long expectedConnectionRevision = 0)
    {
        if (request.Id == Guid.Empty || request.ConnectionId == Guid.Empty || !ValidKey(request.Name) || request.Version < 1 ||
            request.AuthMode is not ("bearer" or "client_credentials" or "token_exchange") || !ValidText(request.RemoteName, 128) || request.Description is null || request.Description.Length > 2048 ||
            !BoundedObjectSchema.IsSupported(request.InputSchema) || !BoundedObjectSchema.IsSupported(request.OutputSchema)) return ApiResults.Invalid();
        var cap = new CapabilityDefinition { Name = request.Name, Version = request.Version, Kind = "tool",
            HandlerKey = McpRegistry.HandlerFor(request.Id), ReadOnly = true,
            Mcp = new(request.ConnectionId, request.AuthMode) { VerifyRemoteSchema = expectedConnectionRevision != 0 },
            InputSchema = request.InputSchema, OutputSchema = request.OutputSchema };
        var raw = DefinitionContent.Encode(cap);
        if (System.Text.Encoding.UTF8.GetByteCount(raw) > 32768) return ApiResults.Invalid();
        var pin = DefinitionContent.Pin(cap);
        return await WriteAsync(actor, "mcp.tool.registered", request.Id, async (c, tx) =>
        {
            await using var cmd = db.Command(c, tx, """
                INSERT INTO execution.mcp_tools(org,project,id,connection_id,capability_version,remote_name,description,capability_json,digest)
                SELECT @org,@project,@id,@connection,@version,@name,@desc,@raw,@digest
                WHERE EXISTS(SELECT 1 FROM execution.mcp_connections WHERE org=@org AND project=@project AND id=@connection
                  AND auth_mode=@mode AND (@revision=0 OR (enabled AND revision=@revision)))
                  AND NOT EXISTS(SELECT 1 FROM execution.mcp_tools WHERE org=@org AND project=@project
                    AND capability_json::jsonb->>'Name'=@localName AND (capability_json::jsonb->>'Version')::int=@localVersion)
                  AND NOT EXISTS(SELECT 1 FROM execution.definition_keys k
                    JOIN execution.task_versions t ON (k.org,k.project,k.version_id)=(t.org,t.project,t.capability_version)
                    WHERE k.org=@org AND k.project=@project AND k.kind='capability'
                        AND k.name=@localName AND k.version=@localVersion)
                ON CONFLICT DO NOTHING
                """, ("id", request.Id), ("connection", request.ConnectionId), ("mode", request.AuthMode), ("version", pin.Id), ("name", request.RemoteName),
                ("desc", request.Description), ("raw", raw), ("digest", pin.Digest), ("localName", cap.Name),
                ("localVersion", cap.Version), ("revision", expectedConnectionRevision));
            return await cmd.ExecuteNonQueryAsync(ct);
        }, ct);
    }

    internal async Task<IResult> SetPermissionAsync(Guid id, SetMcpPermission request, string actor, CancellationToken ct)
    {
        if (id == Guid.Empty || request.ExpectedRevision is < 0 or long.MaxValue) return ApiResults.Invalid();
        return await WriteAsync(actor, "mcp.tool.permission.changed", id, async (c, tx) =>
        {
            var sql = request.ExpectedRevision == 0 ? """
                INSERT INTO execution.tool_permissions(org,project,tool_id,enabled)
                SELECT @org,@project,@id,@enabled WHERE EXISTS(
                    SELECT 1 FROM execution.mcp_tools WHERE org=@org AND project=@project AND id=@id)
                ON CONFLICT DO NOTHING
                """ : """
                UPDATE execution.tool_permissions SET revision=revision+1,enabled=@enabled
                WHERE org=@org AND project=@project AND tool_id=@id AND revision=@expected
                """;
            await using var cmd = db.Command(c, tx, sql, ("id", id), ("enabled", request.Enabled), ("expected", request.ExpectedRevision));
            return await cmd.ExecuteNonQueryAsync(ct);
        }, ct);
    }

    private async Task<IResult> WriteAsync(string actor, string action, Guid id,
        Func<NpgsqlConnection, NpgsqlTransaction, Task<int>> write, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await DirectorySql.LockAdminAsync(c, tx, db.Scope.OrganizationId, db.Scope.ProjectId, actor, ct)) return ApiResults.Error("admin_required", 403);
        await using (var gate = db.Command(c, tx, "SELECT pg_advisory_xact_lock(hashtextextended(@org::text || ':' || @project::text,1810))"))
            await gate.ExecuteNonQueryAsync(ct);
        if (await write(c, tx) != 1) return ApiResults.Conflict();
        await db.AuditAsync(c, tx, actor, action, id, null, ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }
}
