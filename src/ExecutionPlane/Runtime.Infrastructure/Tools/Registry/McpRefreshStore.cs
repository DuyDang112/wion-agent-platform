using System.Text.Json;
using Npgsql;

namespace WionAgent.Runtime.Infrastructure;

public sealed record McpRefreshCredential(string ClientId, string? ClientSecret, string RefreshToken)
{
    public override string ToString() => "MCP refresh credential [redacted]";
}

public sealed record McpOAuthTokens(string AccessToken, DateTimeOffset ExpiresAt, string? RefreshToken)
{
    public override string ToString() => "MCP OAuth response [redacted]";
}

public sealed class McpOAuthTokenEndpoint(HttpClient http) : IDisposable
{
    public void Dispose() => http.Dispose();

    public async Task<McpOAuthTokens?> ExchangeAsync(Uri endpoint, Dictionary<string, string> fields, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new FormUrlEncodedContent(fields) };
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > 16_384) return null;
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var bytes = new byte[16_385];
        var count = await stream.ReadAtLeastAsync(bytes, bytes.Length, false, ct);
        if (count > 16_384) return null;
        using var doc = JsonDocument.Parse(bytes.AsMemory(0, count), new JsonDocumentOptions { AllowDuplicateProperties = false });
        var root = doc.RootElement;
        if (!root.TryGetProperty("token_type", out var type) || !string.Equals(type.GetString(), "Bearer", StringComparison.OrdinalIgnoreCase) ||
            !root.TryGetProperty("access_token", out var access) || !ValidToken(access.GetString()) ||
            !root.TryGetProperty("expires_in", out var expires) || !expires.TryGetInt32(out var seconds) || seconds is < 15 or > 86_400)
            return null;
        var refresh = root.TryGetProperty("refresh_token", out var refreshElement) ? refreshElement.GetString() : null;
        if (refresh is not null && !ValidToken(refresh)) return null;
        return new(access.GetString()!, DateTimeOffset.UtcNow.AddSeconds(seconds - 5), refresh);
    }

    private static bool ValidToken(string? token) => token is { Length: >= 1 and <= 4096 } && token.All(c => c is > ' ' and < '\x7f');
}

public sealed class McpRefreshStore(ProviderCredentialVault vault, McpOAuthTokenEndpoint endpoint)
{
    public async Task<string?> GetAsync(McpConnectionRoute route, Func<CancellationToken, Task<NpgsqlConnection>> open,
        Func<CancellationToken, Task<bool>> authorize, CancellationToken ct)
    {
        if (!route.Refreshable || route.TokenEndpoint is null) return null;
        while (await authorize(ct))
        {
            var snapshot = await ReadAsync(route, open, ct);
            if (snapshot is null) return null;
            var (key, generation, claimed, expired, encrypted) = snapshot.Value;
            if (!expired) return vault.DecryptBound(McpRegistry.Aad(route.Scope, route.ConnectionId, route.Revision, key), key, encrypted);
            if (claimed || !await ClaimAsync(route, generation, open, ct))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), ct);
                continue;
            }
            var raw = vault.DecryptBound(McpRegistry.RefreshAad(route.Scope, route.ConnectionId, route.Revision, generation, key), key, encrypted);
            if (raw is null || JsonSerializer.Deserialize<McpRefreshCredential>(raw) is not { } credential || !await authorize(ct)) return null;
            var fields = new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token", ["client_id"] = credential.ClientId, ["refresh_token"] = credential.RefreshToken
            };
            if (credential.ClientSecret is not null) fields["client_secret"] = credential.ClientSecret;
            // The committed claim is left in place after a failed or interrupted exchange. Reconnect to recover.
            var result = await endpoint.ExchangeAsync(route.TokenEndpoint, fields, ct);
            if (result is null || !await authorize(ct)) return null;
            return await SettleAsync(route, credential, result, generation, key, open, ct) ? result.AccessToken : null;
        }
        return null;
    }

    private static async Task<(string Key, long Generation, bool Claimed, bool Expired, byte[] Encrypted)?> ReadAsync(
        McpConnectionRoute route, Func<CancellationToken, Task<NpgsqlConnection>> open, CancellationToken ct)
    {
        await using var c = await open(ct);
        await using var cmd = Db.Command(c, null, route.Scope, Guid.Empty, """
            SELECT key_id,refresh_generation,refresh_claimed,expires_at<=statement_timestamp(),
                CASE WHEN expires_at>statement_timestamp() THEN encrypted ELSE oauth_refresh END
            FROM execution.mcp_connections WHERE org=@org AND project=@project AND id=@connection
              AND revision=@revision AND enabled AND auth_mode='bearer' AND oauth_refresh IS NOT NULL
            """, ("connection", route.ConnectionId), ("revision", route.Revision));
        await using var row = await cmd.ExecuteReaderAsync(ct);
        return await row.ReadAsync(ct) ? (row.GetString(0), row.GetInt64(1), row.GetBoolean(2), row.GetBoolean(3),
            row.GetFieldValue<byte[]>(4)) : null;
    }

    private static async Task<bool> ClaimAsync(McpConnectionRoute route, long generation,
        Func<CancellationToken, Task<NpgsqlConnection>> open, CancellationToken ct)
    {
        await using var c = await open(ct);
        await using var cmd = Db.Command(c, null, route.Scope, Guid.Empty, """
            UPDATE execution.mcp_connections SET refresh_claimed=true
            WHERE org=@org AND project=@project AND id=@connection AND revision=@revision AND enabled
              AND auth_mode='bearer' AND refresh_generation=@generation AND NOT refresh_claimed AND oauth_refresh IS NOT NULL
              AND expires_at<=statement_timestamp()
            """, ("connection", route.ConnectionId), ("revision", route.Revision), ("generation", generation));
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    private async Task<bool> SettleAsync(McpConnectionRoute route, McpRefreshCredential credential, McpOAuthTokens result,
        long generation, string key, Func<CancellationToken, Task<NpgsqlConnection>> open, CancellationToken ct)
    {
        var refresh = JsonSerializer.Serialize(credential with { RefreshToken = result.RefreshToken ?? credential.RefreshToken });
        if (System.Text.Encoding.UTF8.GetByteCount(refresh) > 4096) return false;
        var encryptedRefresh = vault.EncryptBound(McpRegistry.RefreshAad(route.Scope, route.ConnectionId, route.Revision, generation + 1, key), refresh);
        var access = vault.EncryptBound(McpRegistry.Aad(route.Scope, route.ConnectionId, route.Revision, key), result.AccessToken);
        await using var c = await open(ct);
        await using var cmd = Db.Command(c, null, route.Scope, Guid.Empty, """
            UPDATE execution.mcp_connections SET refresh_claimed=false,refresh_generation=refresh_generation+1,
                encrypted=@access,expires_at=@expiry,oauth_refresh=@refresh
            WHERE org=@org AND project=@project AND id=@connection AND revision=@revision AND enabled
              AND auth_mode='bearer' AND refresh_generation=@generation AND refresh_claimed AND oauth_refresh IS NOT NULL
            """, ("connection", route.ConnectionId), ("revision", route.Revision), ("generation", generation),
            ("access", access), ("expiry", result.ExpiresAt), ("refresh", encryptedRefresh));
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }
}
