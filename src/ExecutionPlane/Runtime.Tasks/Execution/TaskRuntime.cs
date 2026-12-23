using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Tasks;

public sealed class TaskRuntime(
    TaskExecutorRegistry registry,
    Func<Type, ITaskExecutor> resolve)
{
    public async Task<Result<TaskExecutionResult>> ExecuteAsync(
        PreparedTask task,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var request = task.Request;
        if (!DynamicExecution.IsScope(request.Scope) || request.TaskVersionId == Guid.Empty)
        {
            return RuntimeErrors.Fail<TaskExecutionResult>("task_scope_denied", ErrorKind.Forbidden);
        }

        if (registry.Find(task.Pin.Kind) is not { } executor)
        {
            return RuntimeErrors.Fail<TaskExecutionResult>("task_executor_unsupported");
        }

        var result = await resolve(executor)
            .ExecuteAsync(task, ct);
        if (result.IsSuccess && (result.Value.Output?.ArtifactId != ExecutionIdentity.StepOutput(request.Scope) ||
            (result.Value.PureOutputJson is not null) != task.Pin.Kind.IsPure()))
        {
            return RuntimeErrors.Fail<TaskExecutionResult>("task_output_unbound", ErrorKind.Forbidden);
        }

        return result;
    }
}
