using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Definitions;
using WionAgent.Runtime.Tools;

namespace WionAgent.Runtime.Infrastructure;

internal sealed class RegisteredMcpToolAdapter(
    McpConnectionResolver connections,
    McpClientCredentialsTokenClient tokens,
    McpConnector mcp,
    McpRefreshStore refresh) : IToolAdapter
{
    public async Task<Result<ToolDispatch>> PrepareAsync(ToolInvocation invocation, CancellationToken ct)
    {
        if (invocation.Mutation)
        {
            return Denied();
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));

        McpConnectionRoute? route;
        try
        {
            route = await connections.ResolveAsync(invocation, timeout.Token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is OperationCanceledException or System.Text.Json.JsonException or
            InvalidOperationException or Npgsql.NpgsqlException)
        {
            return RuntimeErrors.Fail<ToolDispatch>("mcp_connection_unavailable", ErrorKind.Unavailable);
        }

        if (route is null || route.Route.Handler != invocation.Handler ||
            !Guid.TryParseExact(invocation.Handler[(McpRegistry.Handler.Length + 1)..], "N", out var tool))
        {
            return Denied();
        }

        var pin = new McpDispatchPin(tool, new McpToolBinding(route.ConnectionId, route.Mode), route.Revision);
        return Result<ToolDispatch>.Success(new(route.Route.Endpoint is not null, 10, SendAsync, Mcp: pin));

        async Task<string> SendAsync(string key, Func<CancellationToken, Task<bool>> authorize, CancellationToken token)
        {
            if (route.Refreshable || route.Mode == "client_credentials")
            {
                await ToolDispatch.RequireSendAsync(authorize, token);
            }

            var bearer = route.Refreshable
                ? await refresh.GetAsync(route, c => connections.OpenAsync(route.Scope, c), authorize, token)
                : await tokens.AcquireAsync(route, token);
            if (bearer is null)
            {
                throw new InvalidDataException("Token acquisition failed.");
            }

            return await mcp.CallAsync(
                route.Route.Endpoint!,
                route.Route.McpTool!,
                invocation.InputJson,
                key,
                token,
                bearer,
                false,
                authorize,
                route.ExpectedTool);
        }
    }

    private static Result<ToolDispatch> Denied() => RuntimeErrors.Fail<ToolDispatch>("mcp_connection_denied", ErrorKind.Forbidden);
}
