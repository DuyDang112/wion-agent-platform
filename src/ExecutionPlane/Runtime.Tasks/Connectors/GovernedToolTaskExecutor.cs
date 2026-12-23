using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Tasks;

public sealed class GovernedToolTaskExecutor(IToolInvoker tools) : ITaskExecutor
{
    public async Task<Result<TaskExecutionResult>> ExecuteAsync(
        PreparedTask task,
        CancellationToken ct)
    {
        var result = await tools.InvokeTaskAsync(task, ct);
        if (!result.IsSuccess)
        {
            return Result<TaskExecutionResult>.Failure(result.Error!);
        }

        return result.Value is { State: ActionState.Confirmed, Output: { } output }
            ? Result<TaskExecutionResult>.Success(new(output))
            : RuntimeErrors.Fail<TaskExecutionResult>(
                result.Value.ErrorCode ?? "tool_outcome_unknown",
                ErrorKind.UnknownOutcome);
    }
}
