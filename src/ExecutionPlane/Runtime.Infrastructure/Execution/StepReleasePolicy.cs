using Npgsql;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

internal static class StepReleasePolicy
{
    internal static async Task<StepResult?> CheckAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ExecutionScope scope,
        CompiledNode node,
        StepResult result,
        CapabilityDefinition? preparedCapability,
        CancellationToken ct)
    {
        if (result.Status == "failed")
        {
            return await ObservePendingCallsAsync(connection, transaction, scope, node, result, ct);
        }

        if (result.Status != "completed")
        {
            return result;
        }

        if (node.TaskKind is not (null or TaskKind.Custom or TaskKind.RegisteredTool))
        {
            var capability = preparedCapability ?? await CapabilityReader.ReadAsync(connection, transaction, scope.Project, node, ct);
            if (capability is null || node.CapabilityVersionId is not { } version)
            {
                return null;
            }

            var allowed = node.TaskKind == TaskKind.Mcp
                ? await McpRegistry.AllowsAsync(connection, transaction, scope.Project, version, capability.HandlerKey!, ct)
                : await DeclarativeTaskStore.AllowsAsync(connection, transaction, scope.Project, version, capability, ct);
            if (!allowed)
            {
                return new("failed", null, null, "task_release_denied");
            }
        }

        if (node.FunctionVersionId is { } functionVersion)
        {
            var function = await CapabilityReader.ReadFunctionAsync(connection, transaction, scope.Project, node, ct);
            if (function is null || McpRegistry.IsHandler(function.HandlerKey) &&
                !await McpRegistry.AllowsAsync(connection, transaction, scope.Project, functionVersion, function.HandlerKey!, ct))
            {
                return new("failed", null, null, "tool_release_denied");
            }
        }

        return result;
    }

    private static async Task<StepResult> ObservePendingCallsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ExecutionScope scope,
        CompiledNode node,
        StepResult result,
        CancellationToken ct)
    {
        if ((node.InvokesTool || node.FunctionVersionId is not null) &&
            await ToolCallStore.ReadAsync(connection, transaction, scope, ct) is { State: "dispatching" or "unknown" })
        {
            return new("needs_reconciliation", null, null, "tool_outcome_unknown");
        }

        if (node.Type == "agent")
        {
            for (var slot = 0; slot <= (node.FunctionVersionId is null ? 0 : 1); slot++)
            {
                var pending = await PostgresModelCallStore.ReadRowAsync(connection, transaction, scope, ExecutionIdentity.Call(scope, slot), ct);
                if (pending?.Receipt.State is ModelCallState.Dispatching or ModelCallState.UnknownOutcome)
                {
                    return new("needs_reconciliation", null, null, "model_outcome_unknown");
                }
            }
        }

        return result;
    }
}
