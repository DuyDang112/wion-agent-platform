using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Tasks;

public sealed class DeterministicTaskExecutor : ITaskExecutor
{
    public Task<Result<TaskExecutionResult>> ExecuteAsync(PreparedTask task, CancellationToken ct)
    {
        var output = DeterministicTaskEvaluator.Evaluate(task.Pin.Capability, task.InputJson, ct);
        if (!output.IsSuccess)
        {
            return Task.FromResult(Result<TaskExecutionResult>.Failure(output.Error!));
        }

        var reference = JsonPayload.Reference(ExecutionIdentity.StepOutput(task.Request.Scope), output.Value);
        return Task.FromResult(Result<TaskExecutionResult>.Success(new(reference)
        {
            PureOutputJson = output.Value
        }));
    }
}
