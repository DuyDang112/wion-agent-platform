using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Tools;

namespace WionAgent.Runtime.Infrastructure;

internal sealed class FixedConnectorAdapter(
    ConnectorRoute route,
    ConnectorTransport transport,
    McpConnector mcp) : IToolAdapter
{
    public Task<Result<ToolDispatch>> PrepareAsync(ToolInvocation invocation, CancellationToken ct)
    {
        if (invocation.Mutation != route.Mutation)
        {
            return Task.FromResult(RuntimeErrors.Fail<ToolDispatch>("connector_mode_denied", ErrorKind.Forbidden));
        }

        return Task.FromResult(Result<ToolDispatch>.Success(new(route.Endpoint is not null, 10, SendAsync)));

        async Task<string> SendAsync(string key, Func<CancellationToken, Task<bool>> authorize, CancellationToken token)
        {
            if (route.McpTool is { } name)
            {
                return await mcp.CallAsync(route.Endpoint!, name, invocation.InputJson, key, token, authorizeSend: authorize);
            }

            await ToolDispatch.RequireSendAsync(authorize, token);
            var reply = await transport.PostAsync(route.Endpoint!, invocation.InputJson, key, false, null, false, false, token);
            return reply.Json;
        }
    }
}
