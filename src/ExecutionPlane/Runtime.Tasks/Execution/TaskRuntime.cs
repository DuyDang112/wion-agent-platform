using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Tasks;

public sealed class TaskRuntime(IPinnedTaskReader reader, IRunJsonArtifacts artifacts, TaskExecutorRegistry registry,
    Func<Type, ITaskExecutor> resolve) : ITaskRuntime
{
    public async Task<Result<TaskExecutionResult>> ExecuteAsync(TaskExecutionRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!DynamicExecution.IsScope(request.Scope) || request.TaskVersionId == Guid.Empty)
            return RuntimeErrors.Fail<TaskExecutionResult>("task_scope_denied", ErrorKind.Forbidden);

        var resolved = await reader.GetAsync(request.Scope, request.TaskVersionId, ct);
        if (!resolved.IsSuccess) return Result<TaskExecutionResult>.Failure(resolved.Error!);
        var task = resolved.Value;
        if (task.VersionId != request.TaskVersionId || task.PreparedInput != request.Input ||
            DefinitionContent.Pin(task.Capability) != (task.VersionId, task.Digest))
            return RuntimeErrors.Fail<TaskExecutionResult>("task_pin_denied", ErrorKind.Forbidden);
        if (registry.Find(task.Kind) is not { } executor)
            return RuntimeErrors.Fail<TaskExecutionResult>("task_executor_unsupported");

        var input = await artifacts.ReadAsync(request.Scope, request.Input, ct);
        if (!input.IsSuccess) return Result<TaskExecutionResult>.Failure(input.Error!);
        if (!BoundedObjectSchema.Validate(input.Value, task.Capability.InputSchema))
            return RuntimeErrors.Fail<TaskExecutionResult>("node_input_invalid");

        var result = await resolve(executor).ExecuteAsync(task, request, input.Value, ct);
        if (result.IsSuccess && result.Value.Output?.ArtifactId != ExecutionIdentity.StepOutput(request.Scope))
            return RuntimeErrors.Fail<TaskExecutionResult>("task_output_unbound", ErrorKind.Forbidden);
        return result;
    }
}
