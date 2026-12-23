using Temporalio.Exceptions;
using Temporalio.Workflows;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Workflow.Definitions;
using TemporalWorkflow = Temporalio.Workflows.Workflow;

namespace WionAgent.Runtime.Temporal;

/// <summary>Schedules the activities and approval waits of a pinned workflow plan.</summary>
[Workflow(DynamicExecution.WorkflowType)]
public sealed class DynamicWorkflow
{
    private readonly ApprovalWait _approvalWait = new();

    [WorkflowRun]
    public async Task<WorkflowExecutionResult> RunAsync(WorkflowStart start)
    {
        if (!start.Dynamic || start.WorkflowType != DynamicExecution.WorkflowType ||
            start.DeploymentId == Guid.Empty ||
            TemporalWorkflow.Info.WorkflowId != ExecutionTopology.WorkflowId(start.Scope, start.RunId))
        {
            throw new ApplicationFailureException("Dynamic admission mismatch.", nonRetryable: true);
        }

        var plan = await TemporalWorkflow.ExecuteActivityAsync<CompiledWorkflowPlan>(
            DynamicExecution.PlanActivity,
            [start],
            DynamicActivityOptions.For(start, "plan", DynamicExecution.PlanStep, 10, 3));
        if (plan.CompilerVersion != CompiledWorkflowPlan.CurrentVersion)
        {
            throw new ApplicationFailureException("Dynamic plan version mismatch.", nonRetryable: true);
        }

        string cursor = plan.Entrypoint;
        for (var executed = 0; executed < plan.Nodes.Length; executed++)
        {
            var node = RequireNode(plan, cursor);
            if (node.Type == "parallel")
            {
                await RunParallelGroupAsync(start, plan, node);
                cursor = node.Next!;
                continue;
            }

            if (node.Type == "end")
            {
                return await ExecuteNodeAsync<WorkflowExecutionResult>(start, node);
            }

            var result = node.Type == "approval"
                ? await _approvalWait.WaitAsync(start, node, new(start, node.Id))
                : await ExecuteNodeAsync<StepResult>(start, node);
            if (result.Status != "completed")
            {
                return new(start.RunId, result.Status, null, result.ErrorCode);
            }

            cursor = Next(node, result);
        }

        throw new ApplicationFailureException("Graph execution bound exceeded.", nonRetryable: true);
    }

    [WorkflowSignal(DynamicExecution.ApprovalSignal)]
    public Task ApprovalNotifiedAsync(ApprovalNotice notice)
    {
        _approvalWait.Notify(notice);
        return Task.CompletedTask;
    }

    [WorkflowUpdate(DynamicExecution.ApprovalUpdate)]
    public Task<bool> ApprovalNotifyAckAsync(ApprovalNotice notice) =>
        Task.FromResult(_approvalWait.Notify(notice));

    private static async Task RunParallelGroupAsync(WorkflowStart start, CompiledWorkflowPlan plan, CompiledNode fork)
    {
        var members = fork.Branches!
            .Select(memberId => RunMemberAsync(start, RequireNode(plan, memberId)))
            .ToArray();
        await TemporalWorkflow.WhenAllAsync(members);
    }

    private static async Task RunMemberAsync(WorkflowStart start, CompiledNode member)
    {
        try
        {
            await ExecuteNodeAsync<StepResult>(start, member);
        }
        catch (ActivityFailureException error) when (!TemporalException.IsCanceledException(error))
        {
            // An activity can fail after committing. Join independently verifies every durable receipt.
        }
    }

    private static Task<T> ExecuteNodeAsync<T>(WorkflowStart start, CompiledNode node) =>
        TemporalWorkflow.ExecuteActivityAsync<T>(
            DynamicExecution.Route(node.Type).Activity,
            [new DynamicNodeRequest(start, node.Id)],
            DynamicActivityOptions.For(start, node.Type, node.Id, node.TimeoutSeconds, node.MaxAttempts));

    private static CompiledNode RequireNode(CompiledWorkflowPlan plan, string id) =>
        DynamicExecution.Node(plan, id)
        ?? throw new ApplicationFailureException("Unknown node.", nonRetryable: true);

    private static string Next(CompiledNode node, StepResult result)
    {
        var decision = node.Type is "switch" or "approval";
        var next = decision ? result.Route : node.Next;
        if (next is null || decision && next != node.Default && !node.Cases.Any(branch => branch.Target == next))
        {
            throw new ApplicationFailureException("Route outside pinned graph.", nonRetryable: true);
        }

        return next;
    }
}
