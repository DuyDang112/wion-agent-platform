using Npgsql;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Workflow.Definitions;
using WionAgent.Runtime.Tools;

namespace WionAgent.Runtime.Infrastructure;

internal sealed class ToolCallAuthority(
    NpgsqlDataSource db,
    ArtifactCrypto crypto,
    PublishedCatalog catalog,
    RunActivityAuthorizer auth) : IToolDispatchAuthority
{
    public bool IsBoundTo(
        ExecutionScope scope,
        string activityType) =>
        auth.IsBoundTo(scope) && auth.BoundActivityType == activityType;

    internal async Task<CapabilityDefinition?> VerifyAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ToolInvocation invocation,
        CancellationToken ct)
    {
        var scope = invocation.Scope;
        var run = await DynamicStepRows.LockRunAsync(connection, transaction, scope, ct);
        if (run is not { State: "accepted" or "running" } current ||
            !await auth.CheckDbAsync(connection, transaction, scope, ct))
        {
            return null;
        }

        var published = await catalog.ReadForRunAsync(connection, transaction, scope, current.Digest, ct);
        var plan = published.IsSuccess ? published.Value.Manifest.Plan : null;
        var node = DynamicExecution.Node(plan, scope.StepKey);
        if (plan is null || node is null || !ParallelReadiness.Allows(plan, node, current.Cursor) ||
            !await MatchesInputAsync(connection, transaction, invocation, node, ct))
        {
            return null;
        }

        if (auth.BoundActivityType == DynamicExecution.AgentActivity)
        {
            return await VerifyFunctionAsync(connection, transaction, invocation, plan, node, ct);
        }

        if (auth.BoundActivityType != DynamicExecution.TaskActivity ||
            invocation.Task is not { } task || invocation.Function is not null || !node.InvokesTool ||
            task.Request.Scope != scope || task.Request.Input != invocation.Input ||
            task.Pin.VersionId != invocation.Version || node.TaskKind != task.Pin.Kind ||
            node.CapabilityVersionId != invocation.Version || node.CapabilityDigest != task.Pin.Digest ||
            task.Pin.Capability.HandlerKey != invocation.Handler)
        {
            return null;
        }

        if (invocation.Mutation && (published.Value.Manifest.SideEffectsDisabled ||
            !await MutationPolicy.AllowsAsync(connection, transaction, scope, node, invocation.Input, ct)))
        {
            return null;
        }

        return task.Pin.Capability;
    }

    public async Task<bool> CanSendAsync(
        ToolInvocation invocation,
        ToolDispatch dispatch,
        CancellationToken ct)
    {
        var scope = invocation.Scope;
        await using var c = await Db.OpenAsync(db, scope.Project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (invocation.Mutation)
        {
            var settings = await ProjectExecutionPolicy.ReadAsync(c, tx, scope.Project, false, ct);
            if (settings is not { Mutations: true })
            {
                return false;
            }
        }
        else if (dispatch.Http is not null || dispatch.Mcp is not null)
        {
            await DeclarativeTaskStore.LockProjectAsync(c, tx, scope.Project, false, ct);
        }

        return await auth.CheckDbAsync(c, tx, scope, ct) && await AllowsRouteAsync(c, tx, invocation, dispatch, ct);
    }

    internal static bool MatchesRoute(CapabilityDefinition capability, ToolDispatch dispatch)
    {
        if (capability.TaskSpec?.Http is { } http)
        {
            return dispatch.Http is { Revision: > 0, Fingerprint.Length: 64 } pin && pin.Operation == http &&
                dispatch.Mcp is null;
        }

        if (capability.Mcp is { } mcp)
        {
            return dispatch.Mcp is { Revision: > 0 } pin && pin.ToolId != Guid.Empty &&
                capability.HandlerKey == McpRegistry.HandlerFor(pin.ToolId) &&
                mcp.ConnectionId == pin.Binding.ConnectionId && mcp.AuthMode == pin.Binding.AuthMode &&
                dispatch.Http is null;
        }

        return dispatch.Http is null && dispatch.Mcp is null;
    }

    internal static Task<bool> AllowsRouteAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ToolInvocation invocation,
        ToolDispatch dispatch,
        CancellationToken ct)
    {
        if (dispatch.Http is { } http)
        {
            return DeclarativeTaskStore.AllowsAsync(
                connection,
                transaction,
                invocation.Scope.Project,
                invocation.Version,
                invocation.Task!.Pin.Capability,
                ct,
                http.Revision,
                http.Authentication);
        }

        if (dispatch.Mcp is { } mcp)
        {
            return McpRegistry.AllowsDispatchAsync(connection, transaction, invocation.Scope.Project, invocation.Version, mcp, ct);
        }

        return Task.FromResult(true);
    }

    private async Task<CapabilityDefinition?> VerifyFunctionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ToolInvocation invocation,
        CompiledWorkflowPlan plan,
        CompiledNode node,
        CancellationToken ct)
    {
        var scope = invocation.Scope;
        if (invocation.Task is not null || invocation.Function is not { } function ||
            function.VersionId != invocation.Version || node.FunctionVersionId != invocation.Version ||
            await CapabilityReader.ReadFunctionAsync(connection, transaction, scope.Project, node, ct) is not { } capability ||
            capability.HandlerKey != function.Handler || capability.HandlerKey != invocation.Handler ||
            capability.InputSchema != function.InputSchema || capability.OutputSchema != function.OutputSchema ||
            !JsonPayload.Matches(invocation.Input, invocation.InputJson) ||
            !BoundedObjectSchema.Validate(invocation.InputJson, capability.InputSchema) ||
            !await AgentFunctionReceipt.HasIntentAsync(crypto, connection, transaction, scope, ct) ||
            !await AgentKnowledgeAccess.AllowsContextAsync(connection, transaction, scope, plan, node, ct) ||
            node.ConversationMemory && !(await ConversationMemory.ReadAsync(crypto, connection, transaction, scope, ct)).IsSuccess)
        {
            return null;
        }

        return capability;
    }

    private static async Task<bool> MatchesInputAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ToolInvocation invocation,
        CompiledNode node,
        CancellationToken ct)
    {
        var scope = invocation.Scope;
        var step = await DynamicStepRows.ReadAsync(connection, transaction, scope, scope.StepKey, ct);
        return step is { State: "running" } && step.Attempt == scope.AttemptNo && step.InvocationId == scope.InvocationId &&
            step.CapabilityVersionId == node.CapabilityVersionId && step.Input == invocation.Input;
    }
}
