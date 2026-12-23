using System.Text.Json;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Resources.Domain;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Resources.Infrastructure;

public sealed class McpResourceOAuth(
    McpOAuthTokenEndpoint transport,
    McpOAuthState states,
    McpConnectionMutation connections)
{
    public async Task<Result<Unit>> CompleteAsync(
        CompleteMcpOAuth request,
        string actor,
        CancellationToken cancellationToken)
    {
        if (request.State is not { Length: 43 } || request.Code is not { Length: >= 1 and <= 4096 })
        {
            return Result<Unit>.Failure(ResourceErrors.Invalid);
        }

        var pending = await states.ConsumeAsync(request.State, actor, cancellationToken);
        if (!pending.IsSuccess)
        {
            return Result<Unit>.Failure(pending.Error!);
        }

        var (state, session, route) = pending.Value;
        if (McpOAuthRoutes.TrustedToken(route) is not { } endpoint)
        {
            return Result<Unit>.Failure(ResourceErrors.Invalid);
        }

        var tokens = await ExchangeAsync(endpoint, request.Code, route.RedirectUri, session, cancellationToken);
        if (tokens is null)
        {
            return Result<Unit>.Failure(new Error(
                "oauth_exchange_failed_reconnect", "OAuth exchange failed.", ErrorKind.Validation));
        }

        var refresh = tokens.RefreshToken is { } refreshToken
            ? new McpRefreshCredential(session.ClientId, session.ClientSecret, refreshToken)
            : null;
        var update = new SetMcpConnection(
            route.ServerId, "bearer", null, tokens.AccessToken, true, state.Revision, tokens.ExpiresAt);
        return await connections.SetAsync(state.ConnectionId, update, actor, cancellationToken, refresh);
    }

    private async Task<McpOAuthTokens?> ExchangeAsync(
        Uri endpoint,
        string code,
        string redirect,
        McpOAuthSession session,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        var fields = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = redirect,
            ["client_id"] = session.ClientId,
            ["code_verifier"] = session.Verifier
        };
        if (session.ClientSecret is not null)
        {
            fields["client_secret"] = session.ClientSecret;
        }

        try
        {
            return await transport.ExchangeAsync(endpoint, fields, deadline.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is
            HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}
