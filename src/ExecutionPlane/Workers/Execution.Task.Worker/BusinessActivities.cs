using Microsoft.Extensions.DependencyInjection;
using Temporalio.Activities;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Runtime.Temporal;

namespace WionAgent.Execution.TaskWorker;

public sealed class BusinessActivities(IServiceScopeFactory scopes)
{
    [Activity(DynamicExecution.BusinessActivity)]
    public Task<StepResult> ExecuteAsync(DynamicNodeRequest request) =>
        ActivityScope.RunAsync(scopes, DynamicExecution.Scope(request.Start, request.NodeId),
            DynamicExecution.BusinessActivity, (sp, bound, ct) =>
                sp.GetRequiredService<DynamicNodeExecutor>().ExecuteAsync(request, bound,
                    (step, token) => sp.GetRequiredService<BusinessActivityExecutor>().ExecuteAsync(step, bound, token), ct));
}
