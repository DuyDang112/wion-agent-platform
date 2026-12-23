using Microsoft.Extensions.DependencyInjection;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Definitions;
using WionAgent.Runtime.Tools;

namespace WionAgent.Runtime.Infrastructure;

internal sealed class HttpTaskAdapter(
    HttpTaskOperationResolver routes,
    ConnectorTransport transport,
    [FromKeyedServices(TaskSpec.HttpHandler)] McpClientCredentialsTokenClient tokens) : IToolAdapter
{
    public async Task<Result<ToolDispatch>> PrepareAsync(ToolInvocation invocation, CancellationToken ct)
    {
        if (invocation.Task?.Pin is not { Kind: TaskKind.Http, Capability.TaskSpec.Http: { } pin } task ||
            await routes.ResolveAsync(invocation.Scope, task, ct) is not { } route)
        {
            return RuntimeErrors.Fail<ToolDispatch>("http_task_binding_denied", ErrorKind.Forbidden);
        }

        var message = HttpTaskRequestBinder.Bind(route.Connection, route.Operation, pin, invocation.Input, invocation.InputJson);
        if (message is null)
        {
            return RuntimeErrors.Fail<ToolDispatch>("http_task_mapping_denied");
        }

        var auth = route.Connection.Authentication;
        var access = new HttpDispatchPin(pin, auth.Type, route.Revision, message.Fingerprint);
        return Result<ToolDispatch>.Success(new(route.CanDispatch, route.Operation.Operation.TimeoutSeconds, SendAsync, Http: access));

        async Task<string> SendAsync(string key, Func<CancellationToken, Task<bool>> authorize, CancellationToken token)
        {
            string? bearer = null;
            if (auth.Type == "oauth2-client-credentials")
            {
                await ToolDispatch.RequireSendAsync(authorize, token);
                var credentials = route.Credential!;
                bearer = await tokens.AcquireBearerAsync(
                    route.TokenEndpoint!,
                    credentials.ClientId!,
                    credentials.Secret,
                    string.Join(' ', auth.Scopes!),
                    auth.Audience,
                    token) ?? throw new InvalidDataException("Token acquisition failed.");
            }
            else if (auth.Type == "bearer")
            {
                bearer = route.Credential!.Secret;
            }

            await ToolDispatch.RequireSendAsync(authorize, token);
            var output = await transport.SendTaskAsync(message, key, bearer, token);
            if (!BoundedObjectSchema.Validate(output, route.Operation.Operation.OutputSchema))
            {
                throw new InvalidDataException("HTTP operation output schema mismatch.");
            }

            return output;
        }
    }
}
