using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Resources.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Resources.Infrastructure;

public sealed class McpConnectionMutation(
    ResourcesDbContext context,
    IResourceAdministration administration,
    ProviderCredentialVault vault)
{
    public async Task<Result<Unit>> SetAsync(
        Guid id,
        SetMcpConnection request,
        string actor,
        CancellationToken cancellationToken,
        McpRefreshCredential? refresh = null)
    {
        if (!Valid(id, request))
        {
            return Result<Unit>.Failure(ResourceErrors.Invalid);
        }

        if (request.Secret is not null && !vault.Available)
        {
            return Result<Unit>.Failure(ResourceErrors.CredentialKeyUnavailable);
        }

        var refreshBody = refresh is null ? null : JsonSerializer.Serialize(refresh);
        if (refreshBody is not null && Encoding.UTF8.GetByteCount(refreshBody) > 4096)
        {
            return Result<Unit>.Failure(ResourceErrors.Invalid);
        }

        var next = request.ExpectedRevision + 1;
        var encrypted = request.Secret is null ? null : vault.EncryptBound(
            McpRegistry.Aad(context.Scope, id, next, vault.KeyId), request.Secret);
        var encryptedRefresh = refreshBody is null ? null : vault.EncryptBound(
            McpRegistry.RefreshAad(context.Scope, id, next, 0, vault.KeyId), refreshBody);

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.LockAdminAsync(transaction, administration, actor, cancellationToken))
        {
            return Result<Unit>.Failure(ResourceErrors.AdminRequired);
        }

        await context.LockProjectAsync(transaction, cancellationToken);
        var row = await LoadOrCreateAsync(id, request, cancellationToken);
        if (row is null)
        {
            return Result<Unit>.Failure(ResourceRevision.Conflict);
        }

        row.KeyId = vault.KeyId;
        row.Encrypted = encrypted;
        row.ExpiresAt = request.ExpiresAt?.ToUniversalTime();
        row.Enabled = request.Enabled;
        row.Revision = next;
        row.OauthRefresh = encryptedRefresh;
        row.RefreshGeneration = 0;
        row.RefreshClaimed = false;
        context.AppendAudit(actor, "mcp.connection.changed", id);

        return await context.CommitResourceAsync(transaction, cancellationToken, "mcp_connections_pkey");
    }

    private async Task<McpConnectionsRow?> LoadOrCreateAsync(
        Guid id,
        SetMcpConnection request,
        CancellationToken cancellationToken)
    {
        var clientId = request.ClientId ?? "";
        if (request.ExpectedRevision != 0)
        {
            return await context.Set<McpConnectionsRow>()
                .SingleOrDefaultAsync(
                    row => row.Id == id && row.ServerId == request.ServerId && row.AuthMode == request.AuthMode &&
                        row.ClientId == clientId && row.Revision == request.ExpectedRevision,
                    cancellationToken);
        }

        var serverExists = await context.Set<McpServersRow>().AsNoTracking().AnyAsync(
            server => server.Id == request.ServerId &&
                (request.AuthMode != "client_credentials" || server.TokenEndpoint != ""),
            cancellationToken);
        if (!serverExists)
        {
            return null;
        }

        var row = new McpConnectionsRow
        {
            Org = context.Scope.OrganizationId,
            Project = context.Scope.ProjectId,
            Id = id,
            ServerId = request.ServerId,
            AuthMode = request.AuthMode,
            ClientId = clientId
        };
        context.Add(row);
        return row;
    }

    private static bool Valid(
        Guid id,
        SetMcpConnection request) =>
        id != Guid.Empty && request.ServerId != Guid.Empty &&
        ResourceRevision.IsValid(request.ExpectedRevision, allowCreate: true) &&
        request.AuthMode is "bearer" or "client_credentials" or "token_exchange" &&
        (request.AuthMode != "token_exchange" || !request.Enabled) &&
        (request.AuthMode != "client_credentials" || ResourceInput.IsText(request.ClientId, 256)) &&
        (request.AuthMode != "bearer" || request.ClientId is not { Length: > 0 }) &&
        request.Enabled == (request.Secret is not null) && ResourceInput.IsOptionalSecret(request.Secret) &&
        (request.ExpiresAt is null || request.ExpiresAt > DateTimeOffset.UtcNow);
}
