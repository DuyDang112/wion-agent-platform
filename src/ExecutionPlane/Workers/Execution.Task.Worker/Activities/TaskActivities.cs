using Microsoft.Extensions.DependencyInjection;
using Temporalio.Activities;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Core;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Runtime.Tasks;
using WionAgent.Runtime.Temporal;

namespace WionAgent.Execution.TaskWorker;

internal sealed class TaskActivities(IServiceScopeFactory scopes)
{
    [Activity(DynamicExecution.TaskActivity)]
    public Task<StepResult> ExecuteAsync(DynamicNodeRequest request) =>
        ActivityScope.RunAsync(
            scopes,
            DynamicExecution.Scope(request.Start, request.NodeId),
            DynamicExecution.TaskActivity,
            (services, bound, ct) => services.GetRequiredService<StepExecutionPipeline>().ExecuteAsync(
                request,
                bound,
                (step, token) => ExecutePreparedAsync(services, step, token),
                ct));

    private static async Task<StepExecutionOutcome> ExecutePreparedAsync(
        IServiceProvider services,
        PreparedStep step,
        CancellationToken ct)
    {
        if (step.Task is not { } task)
        {
            return StepExecutionOutcome.Rejected(new("task_pin_denied", "Task pin unavailable.", ErrorKind.Forbidden));
        }

        if (!task.IsSuccess)
        {
            return StepExecutionOutcome.Rejected(task.Error!);
        }

        var output = await services.GetRequiredService<TaskRuntime>()
            .ExecuteAsync(task.Value, ct);
        return output.IsSuccess
            ? new(new("completed", output.Value.Output, null, null), output.Value.PureOutputJson)
            : StepExecutionOutcome.Rejected(output.Error!);
    }
}
