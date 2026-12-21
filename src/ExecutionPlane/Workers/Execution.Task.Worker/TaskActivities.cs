using Microsoft.Extensions.DependencyInjection;
using Temporalio.Activities;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Runtime.Temporal;

namespace WionAgent.Execution.TaskWorker;

internal sealed class TaskActivities(IServiceScopeFactory scopes)
{
    [Activity(DynamicExecution.BusinessActivity)]
    public Task<StepResult> ExecuteBusinessAsync(DynamicNodeRequest request) =>
        ExecuteAsync(request, DynamicExecution.BusinessActivity);

    [Activity(DynamicExecution.ToolActivity)]
    public Task<StepResult> ExecuteToolAsync(DynamicNodeRequest request) =>
        ExecuteAsync(request, DynamicExecution.ToolActivity);

    private Task<StepResult> ExecuteAsync(DynamicNodeRequest request, string activity) =>
        ActivityScope.RunAsync(scopes, DynamicExecution.Scope(request.Start, request.NodeId), activity,
            (services, bound, ct) => services.GetRequiredService<DynamicNodeExecutor>().ExecuteAsync(request, bound,
                async (step, token) =>
                {
                    var result = await services.GetRequiredService<ITaskRuntime>()
                        .ExecuteAsync(new(bound, step.Node.CapabilityVersionId!.Value, step.Input), token);
                    return result.IsSuccess ? new("completed", result.Value.Output, null, null)
                        : ActivityScope.Rejected(result.Error!);
                }, ct));
}
