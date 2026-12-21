using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Tasks;

public sealed class DeterministicTaskExecutor(IRunJsonArtifacts artifacts) : ITaskExecutor
{
    public async Task<Result<TaskExecutionResult>> ExecuteAsync(PinnedTaskDefinition task,
        TaskExecutionRequest request, string input, CancellationToken ct)
    {
        var output = DeterministicTaskEvaluator.Evaluate(task.Capability, input, ct);
        if (!output.IsSuccess) return Result<TaskExecutionResult>.Failure(output.Error!);
        var saved = await artifacts.SaveAsync(request.Scope, ExecutionIdentity.StepOutput(request.Scope), output.Value, ct);
        return saved.IsSuccess ? Result<TaskExecutionResult>.Success(new(saved.Value))
            : Result<TaskExecutionResult>.Failure(saved.Error!);
    }
}
