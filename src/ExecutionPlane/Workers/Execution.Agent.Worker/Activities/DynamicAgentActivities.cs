using Microsoft.Extensions.DependencyInjection;
using Temporalio.Activities;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Core;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Runtime.Temporal;

namespace WionAgent.Execution.Agent.Worker;

public sealed class DynamicAgentActivities(IServiceScopeFactory scopes)
{
    [Activity(DynamicExecution.AgentActivity)]
    public Task<StepResult> ExecuteAsync(DynamicNodeRequest request) =>
        ActivityScope.RunAsync(
            scopes,
            DynamicExecution.Scope(request.Start, request.NodeId),
            DynamicExecution.AgentActivity,
            (services, bound, ct) => services.GetRequiredService<StepExecutionPipeline>().ExecuteAsync(
                request,
                bound,
                (step, token) => ExecutePreparedAsync(services.GetRequiredService<IAgentRuntime>(), bound, step, token),
                ct));

    private static async Task<StepExecutionOutcome> ExecutePreparedAsync(
        IAgentRuntime runtime,
        ExecutionScope scope,
        PreparedStep step,
        CancellationToken ct)
    {
        var request = new AgentRequest(
            scope,
            step.Node.CapabilityVersionId!.Value,
            step.Input,
            scope.RunId,
            0,
            true);
        var result = await runtime.ExecuteAsync(request, ct);
        return result.IsSuccess
            ? new(new("completed", result.Value.Output, null, null))
            : StepExecutionOutcome.Rejected(result.Error!);
    }
}
