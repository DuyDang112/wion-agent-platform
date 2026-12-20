using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Infrastructure;

internal sealed class RegisteredMcpToolInvoker(McpConnectionResolver connections, McpClientCredentialsTokenClient tokens,
    ConnectorTransport transport, McpConnector mcp, ToolCallStore calls, IRunJsonArtifacts artifacts, RunActivityAuthorizer auth,
    McpRefreshStore refresh) : IToolInvoker
{
    public async Task<Result<ToolResult>> InvokeAsync(ToolRequest request, CancellationToken ct)
    {
        if (!request.SideEffectsDisabled || !(await auth.CheckAsync(request.Scope, ct)).IsSuccess) return Denied();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            var route = await connections.ResolveAsync(request, timeout.Token);
            if (route is null) return Denied();
            return await new ExternalToolInvoker(route.Route, transport, mcp, calls, artifacts, null, false,
                token => route.Refreshable ? refresh.GetAsync(route, c => connections.OpenAsync(route.Scope, c), StillAuthorized, token) :
                    tokens.AcquireAsync(route, token), StillAuthorized, route.ExpectedTool, route.Revision)
                .InvokeAsync(request, ct);

            async Task<bool> StillAuthorized(CancellationToken token) =>
                (await auth.CheckAsync(request.Scope, token)).IsSuccess &&
                await connections.ResolveAsync(request, token) is { Route.Endpoint: not null } current &&
                current.Revision == route.Revision;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or
            InvalidOperationException or Npgsql.NpgsqlException)
        { return RuntimeErrors.Fail<ToolResult>("mcp_connection_unavailable", ErrorKind.Unavailable); }
    }
    private static Result<ToolResult> Denied() => RuntimeErrors.Fail<ToolResult>("mcp_connection_denied", ErrorKind.Forbidden);
}
