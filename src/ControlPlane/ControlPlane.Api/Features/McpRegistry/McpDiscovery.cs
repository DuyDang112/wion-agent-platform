using System.Text.Json;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Api;

public sealed record SyncMcpTool(Guid Id, string Name, int Version, string RemoteName, long ExpectedConnectionRevision, bool ConfirmReadOnly);

internal sealed class McpDiscovery(ControlDatabase db, ProviderCredentialVault vault, McpConnector connector,
    McpClientCredentialsTokenClient tokens, McpRegistryService registry, McpRefreshStore refresh)
{
    internal async Task<IResult> ListAsync(Guid id, string actor, CancellationToken ct)
    {
        var result = await DiscoverAsync(id, actor, ct);
        return result is null ? ApiResults.Error("mcp_discovery_unavailable", 422) :
            Results.Ok(new { ConnectionRevision = result.Value.Revision, result.Value.Tools });
    }

    internal async Task<IResult> SyncAsync(Guid id, SyncMcpTool request, string actor, CancellationToken ct)
    {
        if (!request.ConfirmReadOnly || request.ExpectedConnectionRevision < 1) return ApiResults.Invalid();
        var result = await DiscoverAsync(id, actor, ct);
        if (result is null) return ApiResults.Error("mcp_discovery_unavailable", 422);
        if (result.Value.Revision != request.ExpectedConnectionRevision) return ApiResults.Conflict();
        if (result.Value.Tools.SingleOrDefault(tool => tool.Name == request.RemoteName) is not { OutputSchema: { } output } tool)
            return ApiResults.Invalid();
        return await registry.RegisterToolAsync(new(request.Id, id, request.Name, request.Version, tool.Name,
            tool.Description ?? "", tool.InputSchema, output, result.Value.Mode), actor, ct, result.Value.Revision);
    }

    private async Task<(long Revision, string Mode, IReadOnlyList<McpDiscoveredTool> Tools)?> DiscoverAsync(
        Guid id, string actor, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            var route = await ReadAsync(id, actor, timeout.Token);
            if (route is not { Route.Endpoint: { } endpoint }) return null;
            var bearer = route.Refreshable ? await refresh.GetAsync(route, db.OpenAsync,
                async token => (await ReadAsync(id, actor, token))?.Revision == route.Revision, timeout.Token) :
                await tokens.AcquireAsync(route, timeout.Token);
            if (bearer is null || (await ReadAsync(id, actor, timeout.Token))?.Revision != route.Revision) return null;
            var tools = await connector.ListToolsAsync(endpoint, bearer, timeout.Token);
            if ((await ReadAsync(id, actor, timeout.Token))?.Revision != route.Revision) return null;
            return (route.Revision, route.Mode, tools);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidDataException or
            InvalidOperationException or KeyNotFoundException or System.Text.DecoderFallbackException)
        {
            return null;
        }
    }

    private async Task<McpConnectionRoute?> ReadAsync(Guid id, string actor, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await DirectorySql.LockAdminAsync(c, tx, db.Scope.OrganizationId, db.Scope.ProjectId, actor, ct)) return null;
        await using var cmd = db.Command(c, tx, """
            SELECT x.revision,x.auth_mode,x.client_id,x.key_id,x.encrypted,s.endpoint,s.token_endpoint,s.audience,s.scopes,s.server_kind,
              x.oauth_refresh IS NOT NULL,s.authorization_endpoint,s.redirect_uri
            FROM execution.mcp_connections x
            JOIN execution.mcp_servers s ON (s.org,s.project,s.id)=(x.org,x.project,x.server_id)
            WHERE x.org=@org AND x.project=@project AND x.id=@id AND x.enabled
              AND (x.expires_at IS NULL OR x.expires_at>statement_timestamp() OR x.oauth_refresh IS NOT NULL)
              AND x.auth_mode IN ('bearer','client_credentials')
            """, ("id", id));
        await using var row = await cmd.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct) || row.IsDBNull(4) || McpRegistry.TrustedEndpoint(row.GetString(5)) is not { } endpoint)
            return null;
        var mode = row.GetString(1);
        var tokenEndpoint = McpRegistry.TrustedEndpoint(row.GetString(6), true);
        if (mode == "client_credentials" && (tokenEndpoint is null ||
            !McpRegistry.TrustedTokenPair(endpoint.AbsoluteUri, tokenEndpoint.AbsoluteUri))) return null;
        var refreshable = row.GetBoolean(10);
        if (refreshable && (tokenEndpoint is null ||
            !McpRegistry.TrustedOAuthRoute(endpoint.AbsoluteUri, tokenEndpoint.AbsoluteUri, row.GetString(11), row.GetString(12)))) return null;
        var revision = row.GetInt64(0);
        var key = row.GetString(3);
        var secret = vault.DecryptBound(McpRegistry.Aad(db.Scope, id, revision, key), key, row.GetFieldValue<byte[]>(4));
        if (secret is null) return null;
        return new(new ConnectorRoute("", endpoint, false), mode, row.GetString(2), secret, tokenEndpoint,
            row.GetString(7), row.GetString(8), db.Scope, revision, row.GetString(9) == "internal", id, refreshable);
    }
}
