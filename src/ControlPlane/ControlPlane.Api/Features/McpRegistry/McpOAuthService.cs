using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Api;

public sealed record BeginMcpOAuth(Guid ConnectionId, long ExpectedRevision, string ClientId, string? ClientSecret = null)
{
    public override string ToString() => $"Begin OAuth {ConnectionId} [secret redacted]";
}
public sealed record CompleteMcpOAuth(string State, string Code)
{
    public override string ToString() => "Complete MCP OAuth [code redacted]";
}
internal sealed record McpOAuthSession(string ClientId, string? ClientSecret, string Verifier)
{
    public override string ToString() => "MCP OAuth session [redacted]";
}

internal static class McpOAuthEndpoints
{
    internal static bool AllowedAuthorization(string value) => Allowed(value, "WION_MCP_AUTHORIZATION_ENDPOINTS");
    internal static bool AllowedRedirect(string value) => Allowed(value, "WION_MCP_REDIRECT_URIS");
    private static bool Allowed(string value, string variable) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
        uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 && uri.Query.Length == 0 &&
        (Environment.GetEnvironmentVariable(variable) ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Contains(uri.AbsoluteUri, StringComparer.Ordinal);
}

/// <summary>Admin-driven code + PKCE. The callback posts the code/state, consumed before network I/O.</summary>
internal sealed class McpOAuthService(ControlDatabase db, ProviderCredentialVault vault,
    McpRegistryService registry, McpOAuthTokenEndpoint transport)
{
    internal async Task<IResult> BeginAsync(BeginMcpOAuth request, string actor, CancellationToken ct)
    {
        if (request.ConnectionId == Guid.Empty || request.ExpectedRevision < 1 ||
            request.ClientId is not { Length: >= 1 and <= 256 } ||
            request.ClientSecret is { Length: > 1024 } || !vault.Available) return ApiResults.Invalid();
        await using var c = await db.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await DirectorySql.LockAdminAsync(c, tx, db.Scope.OrganizationId, db.Scope.ProjectId, actor, ct)) return ApiResults.Error("admin_required", 403);
        string endpoint, token, authorization, redirect, scopes;
        await using (var cmd = db.Command(c, tx, """
            SELECT s.endpoint,s.token_endpoint,s.authorization_endpoint,s.redirect_uri,s.scopes
            FROM execution.mcp_connections x JOIN execution.mcp_servers s ON (s.org,s.project,s.id)=(x.org,x.project,x.server_id)
            WHERE x.org=@org AND x.project=@project AND x.id=@id AND x.revision=@rev
              AND x.auth_mode='bearer' AND s.server_kind='external'
            """, ("id", request.ConnectionId), ("rev", request.ExpectedRevision)))
        await using (var row = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await row.ReadAsync(ct)) return ApiResults.Conflict();
            endpoint = row.GetString(0); token = row.GetString(1); authorization = row.GetString(2);
            redirect = row.GetString(3); scopes = row.GetString(4);
        }
        if (McpRegistry.TrustedEndpoint(endpoint) is null || McpRegistry.TrustedEndpoint(token, true) is null ||
            !McpOAuthEndpoints.AllowedAuthorization(authorization) || !McpOAuthEndpoints.AllowedRedirect(redirect) ||
            !McpRegistry.TrustedOAuthRoute(endpoint, token, authorization, redirect)) return ApiResults.Invalid();
        var state = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var hash = Hash(state);
        var verifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var body = JsonSerializer.Serialize(new McpOAuthSession(request.ClientId, request.ClientSecret, verifier));
        if (Encoding.UTF8.GetByteCount(body) > 4096) return ApiResults.Invalid();
        var encrypted = vault.EncryptBound(Aad(hash, actor, vault.KeyId), body);
        await using (var cleanup = db.Command(c, tx, """
            DELETE FROM execution.mcp_oauth_states WHERE org=@org AND project=@project
              AND (expires_at<=statement_timestamp() OR (actor=@actor AND connection_id=@id))
            """, ("actor", actor), ("id", request.ConnectionId))) await cleanup.ExecuteNonQueryAsync(ct);
        await using (var insert = db.Command(c, tx, """
            INSERT INTO execution.mcp_oauth_states(org,project,state_hash,actor,connection_id,expected_revision,key_id,encrypted,expires_at)
            VALUES(@org,@project,@state,@actor,@id,@rev,@key,@encrypted,clock_timestamp()+interval '5 minutes')
            """, ("state", hash), ("actor", actor), ("id", request.ConnectionId), ("rev", request.ExpectedRevision),
            ("key", vault.KeyId), ("encrypted", encrypted))) await insert.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        var url = QueryHelpers.AddQueryString(authorization, new Dictionary<string, string?>
        {
            ["response_type"] = "code", ["client_id"] = request.ClientId, ["redirect_uri"] = redirect,
            ["scope"] = scopes, ["state"] = state, ["code_challenge"] = challenge, ["code_challenge_method"] = "S256"
        });
        return Results.Ok(new { AuthorizationUrl = url, ExpiresIn = 300 });
    }

    internal async Task<IResult> CompleteAsync(CompleteMcpOAuth request, string actor, CancellationToken ct)
    {
        if (request.State is not { Length: 43 } || request.Code is not { Length: >= 1 and <= 4096 })
            return ApiResults.Invalid();
        var hash = Hash(request.State);
        Guid connection, server; long revision;
        string endpoint, token, authorization, redirect; McpOAuthSession? session;
        await using (var c = await db.OpenAsync(ct))
        await using (var tx = await c.BeginTransactionAsync(ct))
        {
            if (!await DirectorySql.LockAdminAsync(c, tx, db.Scope.OrganizationId, db.Scope.ProjectId, actor, ct)) return ApiResults.Error("admin_required", 403);
            await using (var cmd = db.Command(c, tx, """
                DELETE FROM execution.mcp_oauth_states WHERE org=@org AND project=@project AND actor=@actor
                  AND state_hash=@hash AND expires_at>statement_timestamp()
                RETURNING connection_id,expected_revision,key_id,encrypted
                """, ("hash", hash), ("actor", actor)))
            await using (var row = await cmd.ExecuteReaderAsync(ct))
            {
                if (!await row.ReadAsync(ct)) return ApiResults.Error("oauth_state_invalid", 409);
                connection = row.GetGuid(0); revision = row.GetInt64(1);
                var decoded = vault.DecryptBound(Aad(hash, actor, row.GetString(2)), row.GetString(2), row.GetFieldValue<byte[]>(3));
                session = decoded is null ? null : JsonSerializer.Deserialize<McpOAuthSession>(decoded);
            }
            if (session is null) return ApiResults.Invalid();
            await using (var cmd = db.Command(c, tx, """
                SELECT s.id,s.endpoint,s.token_endpoint,s.authorization_endpoint,s.redirect_uri
                FROM execution.mcp_connections x JOIN execution.mcp_servers s ON (s.org,s.project,s.id)=(x.org,x.project,x.server_id)
                WHERE x.org=@org AND x.project=@project AND x.id=@id AND x.revision=@rev AND x.auth_mode='bearer'
                """, ("id", connection), ("rev", revision)))
            await using (var row = await cmd.ExecuteReaderAsync(ct))
            {
                if (!await row.ReadAsync(ct)) return ApiResults.Conflict();
                server = row.GetGuid(0); endpoint = row.GetString(1); token = row.GetString(2);
                authorization = row.GetString(3); redirect = row.GetString(4);
            }
            await tx.CommitAsync(ct);
        }
        if (McpRegistry.TrustedEndpoint(endpoint) is null || McpRegistry.TrustedEndpoint(token, true) is not { } tokenUri ||
            !McpOAuthEndpoints.AllowedAuthorization(authorization) || !McpOAuthEndpoints.AllowedRedirect(redirect) ||
            !McpRegistry.TrustedOAuthRoute(endpoint, token, authorization, redirect)) return ApiResults.Invalid();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        var fields = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["code"] = request.Code, ["redirect_uri"] = redirect,
            ["client_id"] = session.ClientId, ["code_verifier"] = session.Verifier
        };
        if (session.ClientSecret is not null) fields["client_secret"] = session.ClientSecret;
        McpOAuthTokens? result;
        try { result = await transport.ExchangeAsync(tokenUri, fields, deadline.Token); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException)
        { return ApiResults.Error("oauth_exchange_failed_reconnect", 422); }
        if (result is null) return ApiResults.Error("oauth_exchange_failed_reconnect", 422);
        var refresh = result.RefreshToken is { } refreshToken ? new McpRefreshCredential(session.ClientId, session.ClientSecret, refreshToken) : null;
        return await registry.SetConnectionAsync(connection, new(server, "bearer", null, result.AccessToken, true,
            revision, result.ExpiresAt), actor, ct, refresh);
    }

    private static string Hash(string state) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state)));
    private byte[] Aad(string hash, string actor, string keyId) =>
        Encoding.UTF8.GetBytes($"wion:mcp-oauth:{db.Scope.OrganizationId:N}:{db.Scope.ProjectId:N}:{hash}:{actor}:{keyId}");
}
