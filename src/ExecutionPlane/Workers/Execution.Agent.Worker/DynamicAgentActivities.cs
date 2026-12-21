using Microsoft.Extensions.DependencyInjection;
using Temporalio.Activities;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Runtime.Temporal;

namespace WionAgent.Execution.Agent.Worker;

public sealed class DynamicAgentActivities(IServiceScopeFactory scopes)
{
    [Activity(DynamicExecution.AgentActivity)]
    public Task<StepResult> ExecuteAsync(DynamicNodeRequest request) =>
        ActivityScope.RunAsync(scopes, DynamicExecution.Scope(request.Start, request.NodeId),
            DynamicExecution.AgentActivity, (sp, bound, ct) =>
                sp.GetRequiredService<DynamicNodeExecutor>().ExecuteAsync(request, bound, async (step, token) =>
                {
                    var agentRequest = new AgentRequest(bound, step.Node.CapabilityVersionId!.Value,
                        step.Input, bound.RunId, 0, true);
                    var result = await sp.GetRequiredService<IAgentRuntime>().ExecuteAsync(agentRequest, token);
                    return result.IsSuccess
                        ? new StepResult("completed", result.Value.Output, null, null)
                        : ActivityScope.Rejected(result.Error!);
                }, ct));
}
