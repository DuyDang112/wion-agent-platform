using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Resources.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Resources.Infrastructure;

public sealed record McpDiscoveryResponse(
    long ConnectionRevision,
    IReadOnlyList<McpDiscoveredTool> Tools);

internal sealed record McpDiscoverySnapshot(
    long Revision,
    string Mode,
    IReadOnlyList<McpDiscoveredTool> Tools);

public sealed class McpResourceDiscovery(
    McpDiscoveryRouteReader routes,
    McpConnector connector,
    McpClientCredentialsTokenClient tokens,
    McpToolRegistration registration,
    McpRefreshStore refresh)
{
    private static readonly Error Unavailable = new(
        "mcp_discovery_unavailable",
        "MCP discovery unavailable.",
        ErrorKind.Validation);

    private static readonly Error SchemaChanged = new(
        "mcp_schema_changed",
        "MCP tool schema changed since discovery.",
        ErrorKind.Conflict);

    public async Task<Result<McpDiscoveryResponse>> ListAsync(
        Guid id,
        string actor,
        CancellationToken cancellationToken)
    {
        var snapshot = await DiscoverAsync(id, actor, cancellationToken);
        return snapshot is null
            ? Result<McpDiscoveryResponse>.Failure(Unavailable)
            : Result<McpDiscoveryResponse>.Success(new(snapshot.Revision, snapshot.Tools));
    }

    public async Task<Result<Unit>> SyncAsync(
        Guid id,
        SyncMcpTool request,
        string actor,
        CancellationToken cancellationToken)
    {
        if (!request.ConfirmReadOnly || request.ExpectedConnectionRevision < 1 ||
            (request.ExpectedInputSchema is null) != (request.ExpectedOutputSchema is null))
        {
            return Result<Unit>.Failure(ResourceErrors.Invalid);
        }

        var snapshot = await DiscoverAsync(id, actor, cancellationToken);
        if (snapshot is null)
        {
            return Result<Unit>.Failure(Unavailable);
        }

        if (snapshot.Revision != request.ExpectedConnectionRevision)
        {
            return Result<Unit>.Failure(ResourceRevision.Conflict);
        }

        var remote = snapshot.Tools.SingleOrDefault(tool => tool.Name == request.RemoteName);
        if (request.ExpectedInputSchema is not null &&
            (remote?.InputSchema != request.ExpectedInputSchema || remote.OutputSchema != request.ExpectedOutputSchema))
        {
            return Result<Unit>.Failure(SchemaChanged);
        }

        if (remote is not { OutputSchema: { } output })
        {
            return Result<Unit>.Failure(ResourceErrors.Invalid);
        }

        var registrationRequest = new RegisterMcpTool(
            request.Id,
            id,
            request.Name,
            request.Version,
            remote.Name,
            remote.Description ?? "",
            remote.InputSchema,
            output,
            snapshot.Mode);
        return await registration.RegisterAsync(registrationRequest, actor, snapshot.Revision, cancellationToken);
    }

    private async Task<McpDiscoverySnapshot?> DiscoverAsync(
        Guid id,
        string actor,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            var route = await routes.ReadAsync(id, actor, deadline.Token);
            if (route is not { Route.Endpoint: { } endpoint })
            {
                return null;
            }

            async Task<bool> CurrentAsync(CancellationToken token) =>
                (await routes.ReadAsync(id, actor, token))?.Revision == route.Revision;

            var bearer = route.Refreshable
                ? await refresh.GetAsync(route, routes.OpenPeerAsync, CurrentAsync, deadline.Token)
                : await tokens.AcquireAsync(route, deadline.Token);
            if (bearer is null || !await CurrentAsync(deadline.Token))
            {
                return null;
            }

            var tools = await connector.ListToolsAsync(endpoint, bearer, deadline.Token);
            return await CurrentAsync(deadline.Token) ? new(route.Revision, route.Mode, tools) : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or
            JsonException or InvalidDataException or InvalidOperationException or KeyNotFoundException or
            DecoderFallbackException)
        {
            return null;
        }
    }
}
