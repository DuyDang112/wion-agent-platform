using Microsoft.Extensions.DependencyInjection;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure;

internal sealed class HttpTaskToolInvoker(IPinnedTaskReader tasks, HttpTaskOperationResolver routes,
    ConnectorTransport transport, McpConnector mcp, ToolCallStore calls, IRunJsonArtifacts artifacts,
    [FromKeyedServices(TaskSpec.HttpHandler)] McpClientCredentialsTokenClient tokens) : IToolInvoker
{
    public async Task<Result<ToolResult>> InvokeAsync(ToolRequest request, CancellationToken ct)
    {
        var resolved = await tasks.GetAsync(request.Scope, request.ToolVersionId, ct);
        if (!resolved.IsSuccess) return Result<ToolResult>.Failure(resolved.Error!);
        var task = resolved.Value;
        if (task is not { Kind: TaskKind.Http, Capability.TaskSpec.Http: { } spec } || task.PreparedInput != request.Input ||
            await routes.ResolveAsync(request, task, ct) is not { } route)
            return RuntimeErrors.Fail<ToolResult>("http_task_binding_denied", ErrorKind.Forbidden);

        var input = await artifacts.ReadAsync(request.Scope, request.Input, ct);
        if (!input.IsSuccess) return Result<ToolResult>.Failure(input.Error!);
        if (HttpTaskRequestBinder.Bind(route.Connection, route.Operation, spec, request.Input, input.Value) is not { } message)
            return RuntimeErrors.Fail<ToolResult>("http_task_mapping_denied");

        var configuration = route.Connection.Authentication;
        var endpoint = HttpTaskTrust.TokenEndpoint(route.Connection);
        Func<CancellationToken, Task<string?>>? acquire = configuration.Type == "oauth2-client-credentials" &&
            endpoint is not null && route.Credential is { ClientId: { } client } credential
            ? token => tokens.AcquireBearerAsync(endpoint, client, credential.Secret,
                string.Join(' ', configuration.Scopes!), configuration.Audience, token)
            : null;

        var dispatch = new HttpToolDispatch(message.Fingerprint, route.Revision, route.Operation.Operation.TimeoutSeconds,
            async (key, bearer, token) =>
            {
                var json = await transport.SendTaskAsync(message, key, bearer, token);
                if (!BoundedObjectSchema.Validate(json, route.Operation.Operation.OutputSchema))
                    throw new InvalidDataException("HTTP operation output schema mismatch.");
                return json;
            });
        return await new ExternalToolInvoker(new(TaskSpec.HttpHandler, route.CanDispatch ? message.Endpoint : null,
                !task.Capability.ReadOnly), transport, mcp, calls, artifacts,
            configuration.Type == "bearer" ? route.Credential?.Secret : null, false,
            acquire, async token => await routes.ResolveAsync(request, task, token) is { CanDispatch: true } current &&
                current.Revision == route.Revision, httpTask: dispatch).InvokeAsync(request, ct);
    }
}
