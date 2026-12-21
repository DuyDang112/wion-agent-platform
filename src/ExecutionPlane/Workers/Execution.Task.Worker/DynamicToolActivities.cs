using Microsoft.Extensions.DependencyInjection;
using Temporalio.Activities;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Temporal;

namespace WionAgent.Execution.TaskWorker;

public sealed class DynamicToolActivities(IServiceScopeFactory scopes)
{
    [Activity(DynamicExecution.ToolActivity)]
    public Task<StepResult> ExecuteAsync(DynamicNodeRequest request) =>
        ActivityScope.RunAsync(scopes, DynamicExecution.Scope(request.Start, request.NodeId),
            DynamicExecution.ToolActivity, (sp, bound, ct) =>
                sp.GetRequiredService<DynamicNodeExecutor>().ExecuteAsync(request, bound, async (step, token) =>
                {
                    if (step.Capability is not { HandlerKey: { } handler } capability ||
                        sp.GetKeyedService<IToolInvoker>(McpRegistry.DispatchKey(handler)) is not { } invoker)
                        return new StepResult("failed", null, null, "tool_handler_not_registered");
                    var result = await invoker.InvokeAsync(
                        new(bound, step.Node.CapabilityVersionId!.Value, step.Input,
                            capability.ReadOnly ? null : ToolCallStore.ActionKey(bound), capability.ReadOnly), token);
                    if (!result.IsSuccess) return ActivityScope.Rejected(result.Error!);
                    return result.Value is { State: ActionState.Confirmed, Output: not null }
                        ? new StepResult("completed", result.Value.Output, null, null)
                        : new StepResult("needs_reconciliation", null, null, result.Value.ErrorCode ?? "tool_outcome_unknown");
                }, ct));
}
