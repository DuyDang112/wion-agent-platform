using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Resources.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Resources.Infrastructure;

public sealed record McpAuthorization(
    string AuthorizationUrl,
    int ExpiresIn);

public sealed class McpOAuthState(
    ResourcesDbContext context,
    IResourceAdministration administration,
    ProviderCredentialVault vault)
{
    public async Task<Result<McpAuthorization>> BeginAsync(
        BeginMcpOAuth request,
        string actor,
        CancellationToken cancellationToken)
    {
        if (request.ConnectionId == Guid.Empty || request.ExpectedRevision < 1 ||
            request.ClientId is not { Length: >= 1 and <= 256 } ||
            request.ClientSecret is { Length: > 1024 } || !vault.Available)
        {
            return Result<McpAuthorization>.Failure(ResourceErrors.Invalid);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.LockAdminAsync(transaction, administration, actor, cancellationToken))
        {
            return Result<McpAuthorization>.Failure(ResourceErrors.AdminRequired);
        }

        var route = await ReadRouteAsync(
            request.ConnectionId, request.ExpectedRevision, true, cancellationToken);
        if (route is null)
        {
            return Result<McpAuthorization>.Failure(ResourceRevision.Conflict);
        }

        if (McpOAuthRoutes.TrustedToken(route) is null)
        {
            return Result<McpAuthorization>.Failure(ResourceErrors.Invalid);
        }

        var state = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var verifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var pending = await StageAsync(request, actor, state, verifier, cancellationToken);
        if (!pending.IsSuccess)
        {
            return Result<McpAuthorization>.Failure(pending.Error!);
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var url = QueryHelpers.AddQueryString(route.AuthorizationEndpoint, new Dictionary<string, string?>
        {
            ["response_type"] = "code",
            ["client_id"] = request.ClientId,
            ["redirect_uri"] = route.RedirectUri,
            ["scope"] = route.Scopes,
            ["state"] = state,
            ["code_challenge"] = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),
            ["code_challenge_method"] = "S256"
        });
        return Result<McpAuthorization>.Success(new(url, 300));
    }

    private async Task<Result<Unit>> StageAsync(
        BeginMcpOAuth request,
        string actor,
        string state,
        string verifier,
        CancellationToken cancellationToken)
    {
        var hash = Hash(state);
        var body = JsonSerializer.Serialize(new McpOAuthSession(request.ClientId, request.ClientSecret, verifier));
        if (Encoding.UTF8.GetByteCount(body) > 4096)
        {
            return Result<Unit>.Failure(ResourceErrors.Invalid);
        }

        var encrypted = vault.EncryptBound(Aad(hash, actor, vault.KeyId), body);
        await context.Set<McpOauthStatesRow>()
            .Where(row => row.ExpiresAt <= ResourceDatabaseClock.StatementTimestamp() ||
                row.Actor == actor && row.ConnectionId == request.ConnectionId)
            .ExecuteDeleteAsync(cancellationToken);

        var timestamp = await context.ReadClockAsync(cancellationToken);
        context.Add(new McpOauthStatesRow
        {
            Org = context.Scope.OrganizationId,
            Project = context.Scope.ProjectId,
            StateHash = hash,
            Actor = actor,
            ConnectionId = request.ConnectionId,
            ExpectedRevision = request.ExpectedRevision,
            KeyId = vault.KeyId,
            Encrypted = encrypted,
            ExpiresAt = timestamp.AddMinutes(5)
        });
        return Result<Unit>.Success(default);
    }

    internal async Task<Result<PendingMcpExchange>> ConsumeAsync(
        string state,
        string actor,
        CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.LockAdminAsync(transaction, administration, actor, cancellationToken))
        {
            return Result<PendingMcpExchange>.Failure(ResourceErrors.AdminRequired);
        }

        var hash = Hash(state);
        var pending = await context.ConsumeMcpOAuthStateAsync(hash, actor, cancellationToken);
        if (pending is null)
        {
            return Result<PendingMcpExchange>.Failure(new Error(
                "oauth_state_invalid", "OAuth state unavailable.", ErrorKind.Conflict));
        }

        var raw = vault.DecryptBound(Aad(hash, actor, pending.KeyId), pending.KeyId, pending.Encrypted);
        var session = raw is null ? null : JsonSerializer.Deserialize<McpOAuthSession>(raw);
        if (session is null)
        {
            return Result<PendingMcpExchange>.Failure(ResourceErrors.Invalid);
        }

        var route = await ReadRouteAsync(pending.ConnectionId, pending.Revision, false, cancellationToken);
        if (route is null)
        {
            return Result<PendingMcpExchange>.Failure(ResourceRevision.Conflict);
        }

        await transaction.CommitAsync(cancellationToken);
        return Result<PendingMcpExchange>.Success(new(pending, session, route));
    }

    private Task<McpOAuthRoute?> ReadRouteAsync(
        Guid id,
        long revision,
        bool externalOnly,
        CancellationToken cancellationToken) =>
        (from connection in context.Set<McpConnectionsRow>().AsNoTracking()
         join server in context.Set<McpServersRow>().AsNoTracking() on connection.ServerId equals server.Id
         where connection.Id == id && connection.Revision == revision && connection.AuthMode == "bearer" &&
             (!externalOnly || server.ServerKind == "external")
         select new McpOAuthRoute(
             server.Id,
             server.Endpoint,
             server.TokenEndpoint,
             server.AuthorizationEndpoint,
             server.RedirectUri,
             server.Scopes))
            .SingleOrDefaultAsync(cancellationToken);

    private static string Hash(string state) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(state)));

    private byte[] Aad(
        string hash,
        string actor,
        string keyId) =>
        Encoding.UTF8.GetBytes(
            $"wion:mcp-oauth:{context.Scope.OrganizationId:N}:{context.Scope.ProjectId:N}:{hash}:{actor}:{keyId}");
}

internal sealed record McpOAuthSession(
    string ClientId,
    string? ClientSecret,
    string Verifier)
{
    public override string ToString() => "MCP OAuth session [redacted]";
}

internal sealed record PendingMcpExchange(
    ConsumedMcpOAuthState State,
    McpOAuthSession Session,
    McpOAuthRoute Route);
