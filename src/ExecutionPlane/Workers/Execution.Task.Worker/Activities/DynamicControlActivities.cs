using Microsoft.Extensions.DependencyInjection;
using Temporalio.Activities;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Runtime.Core;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Runtime.Temporal;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Execution.TaskWorker;

internal sealed class DynamicControlActivities(IServiceScopeFactory scopes)
{
    [Activity(DynamicExecution.PlanActivity)]
    public Task<CompiledWorkflowPlan> LoadPlanAsync(WorkflowStart start) =>
        ActivityScope.RunAsync(
            scopes,
            DynamicExecution.Scope(start, DynamicExecution.PlanStep),
            DynamicExecution.PlanActivity,
            async (sp, bound, ct) =>
            {
                var result = await sp.GetRequiredService<DynamicPlanReader>()
                    .LoadAsync(start, bound, ct);
                return result.IsSuccess
                    ? result.Value
                    : throw new DynamicExecutionRejectedException(result.Error!.Code);
            });

    [Activity(DynamicExecution.SwitchActivity)]
    public Task<StepResult> SwitchAsync(DynamicNodeRequest request) =>
        ActivityScope.RunAsync(
            scopes,
            DynamicExecution.Scope(request.Start, request.NodeId),
            DynamicExecution.SwitchActivity,
            (sp, bound, ct) => sp.GetRequiredService<StepExecutionPipeline>().ExecuteAsync(
                request,
                bound,
                (step, token) => EvaluateConditionAsync(sp.GetRequiredService<IRunJsonArtifacts>(), bound, step, token),
                ct));

    private static async Task<StepExecutionOutcome> EvaluateConditionAsync(
        IRunJsonArtifacts artifacts,
        ExecutionScope scope,
        PreparedStep step,
        CancellationToken ct)
    {
        var input = await artifacts.ReadAsync(scope, step.Input, ct);
        if (!input.IsSuccess)
        {
            return StepExecutionOutcome.Rejected(input.Error!);
        }

        var route = ConditionEvaluator.Select(step.Node, input.Value);
        return route is null
            ? new(new("failed", null, null, "condition_invalid"))
            : new(new("completed", null, route, null));
    }

    [Activity(DynamicExecution.GraphActivity)]
    public Task<StepResult> GraphAsync(DynamicNodeRequest request) =>
        ActivityScope.RunAsync(
            scopes,
            DynamicExecution.Scope(request.Start, request.NodeId),
            DynamicExecution.GraphActivity,
            (sp, bound, ct) => sp.GetRequiredService<GraphControlExecutor>().ExecuteAsync(request, bound, ct));

    [Activity(DynamicExecution.ApprovalActivity)]
    public Task<ApprovalObservation> ApprovalAsync(DynamicNodeRequest request) =>
        ActivityScope.RunAsync(
            scopes,
            DynamicExecution.Scope(request.Start, request.NodeId),
            DynamicExecution.ApprovalActivity,
            (sp, bound, ct) => sp.GetRequiredService<ApprovalNodeExecutor>().OpenAsync(request, bound, ct));

    [Activity(DynamicExecution.ApprovalResolveActivity)]
    public Task<ApprovalObservation> ResolveApprovalAsync(DynamicNodeRequest request) =>
        ActivityScope.RunAsync(
            scopes,
            DynamicExecution.Scope(request.Start, request.NodeId),
            DynamicExecution.ApprovalResolveActivity,
            (sp, bound, ct) => sp.GetRequiredService<ApprovalNodeExecutor>().ResolveAsync(request, bound, ct));

    [Activity(DynamicExecution.FinishActivity)]
    public Task<WorkflowExecutionResult> FinishAsync(DynamicNodeRequest request) =>
        ActivityScope.RunAsync(
            scopes,
            DynamicExecution.Scope(request.Start, request.NodeId),
            DynamicExecution.FinishActivity,
            async (sp, bound, ct) =>
            {
                var result = await sp.GetRequiredService<DynamicRunFinalizer>()
                    .FinishAsync(request, bound, ct);
                return result.IsSuccess
                    ? result.Value
                    : throw new DynamicExecutionRejectedException(result.Error!.Code);
            });
}
