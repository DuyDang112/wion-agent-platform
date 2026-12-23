using Microsoft.EntityFrameworkCore;
using Npgsql;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Resources.Infrastructure;

public sealed class McpDiscoveryRouteReader(
    ResourcesDbContext context,
    IResourceAdministration administration,
    ProviderCredentialVault vault)
{
    internal Task<NpgsqlConnection> OpenPeerAsync(CancellationToken cancellationToken) =>
        context.OpenPeerAsync(cancellationToken);

    internal async Task<McpConnectionRoute?> ReadAsync(
        Guid id,
        string actor,
        CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.LockAdminAsync(transaction, administration, actor, cancellationToken))
        {
            return null;
        }

        var query =
            from connection in context.Set<McpConnectionsRow>().AsNoTracking()
            join server in context.Set<McpServersRow>().AsNoTracking() on connection.ServerId equals server.Id
            where connection.Id == id && connection.Enabled &&
                (connection.ExpiresAt == null || connection.ExpiresAt > ResourceDatabaseClock.StatementTimestamp() ||
                    connection.OauthRefresh != null) &&
                (connection.AuthMode == "bearer" || connection.AuthMode == "client_credentials")
            select new
            {
                connection.Revision,
                connection.AuthMode,
                connection.ClientId,
                connection.KeyId,
                connection.Encrypted,
                server.Endpoint,
                server.TokenEndpoint,
                server.Audience,
                server.Scopes,
                server.ServerKind,
                server.AuthorizationEndpoint,
                server.RedirectUri,
                Refreshable = connection.OauthRefresh != null
            };
        var row = await query.SingleOrDefaultAsync(cancellationToken);

        if (row?.Encrypted is null || McpRegistry.TrustedEndpoint(row.Endpoint) is not { } endpoint)
        {
            return null;
        }

        var token = McpRegistry.TrustedEndpoint(row.TokenEndpoint, token: true);
        if (row.AuthMode == "client_credentials" && (token is null ||
            !McpRegistry.TrustedTokenPair(endpoint.AbsoluteUri, token.AbsoluteUri)))
        {
            return null;
        }

        if (row.Refreshable && (token is null || !McpRegistry.TrustedOAuthRoute(
            endpoint.AbsoluteUri, token.AbsoluteUri, row.AuthorizationEndpoint, row.RedirectUri)))
        {
            return null;
        }

        var aad = McpRegistry.Aad(context.Scope, id, row.Revision, row.KeyId);
        var secret = vault.DecryptBound(aad, row.KeyId, row.Encrypted);
        return secret is null ? null : new McpConnectionRoute(
            new ConnectorRoute("", endpoint, false),
            row.AuthMode,
            row.ClientId,
            secret,
            token,
            row.Audience,
            row.Scopes,
            context.Scope,
            row.Revision,
            row.ServerKind == "internal",
            id,
            row.Refreshable);
    }
}
