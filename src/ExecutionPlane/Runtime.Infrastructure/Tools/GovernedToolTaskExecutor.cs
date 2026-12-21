using Microsoft.Extensions.DependencyInjection;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Infrastructure;

public sealed class GovernedToolTaskExecutor(IServiceProvider services) : ITaskExecutor
{
    public async Task<Result<TaskExecutionResult>> ExecuteAsync(PinnedTaskDefinition task,
        TaskExecutionRequest request, string input, CancellationToken ct)
    {
        if (task.Capability.HandlerKey is not { } key ||
            services.GetKeyedService<IToolInvoker>(McpRegistry.DispatchKey(key)) is not { } invoker)
            return RuntimeErrors.Fail<TaskExecutionResult>("tool_handler_not_registered");

        var readOnly = task.Capability.ReadOnly;
        // The invoker resolves the authorized artifact and owns the dispatch claim and receipt.
        var result = await invoker.InvokeAsync(new(request.Scope, task.VersionId, request.Input,
            readOnly ? null : ToolCallStore.ActionKey(request.Scope), readOnly), ct);
        if (!result.IsSuccess) return Result<TaskExecutionResult>.Failure(result.Error!);
        return result.Value is { State: ActionState.Confirmed, Output: { } output }
            ? Result<TaskExecutionResult>.Success(new(output))
            : RuntimeErrors.Fail<TaskExecutionResult>(result.Value.ErrorCode ?? "tool_outcome_unknown", ErrorKind.UnknownOutcome);
    }
}
