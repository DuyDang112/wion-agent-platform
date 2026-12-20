using Temporalio.Common;
using Temporalio.Exceptions;
using Temporalio.Workflows;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Temporal;

/// <summary>Generic sequential DAG interpreter. No DB access, provider I/O, parsing YAML, ambient configuration or secrets.</summary>
[Workflow(DynamicExecution.WorkflowType)]
public sealed partial class DynamicWorkflow
{
    [WorkflowRun]
    public async Task<WorkflowExecutionResult> RunAsync(WorkflowStart start)
    {
        if (!start.Dynamic || DynamicExecution.IsProviderProfile(start.DeploymentId) ||
            Temporalio.Workflows.Workflow.Info.WorkflowId != DefaultExecutionProfile.WorkflowId(start.Scope, start.RunId))
            throw new ApplicationFailureException("Dynamic admission mismatch.", nonRetryable: true);

        var plan = await Temporalio.Workflows.Workflow.ExecuteActivityAsync<CompiledWorkflowPlan>(
            DynamicExecution.PlanActivity, [start], Options(start, "plan", DynamicExecution.PlanStep, 10, 3));

        string cursor = plan.Entrypoint;
        // Compiler forbids loops; this runtime bound guards malformed plan/result.
        for (var executed = 0; executed < plan.Nodes.Length; executed++)
        {
            var node = DynamicExecution.Node(plan, cursor)
                ?? throw new ApplicationFailureException("Unknown node.", nonRetryable: true);
            var request = new DynamicNodeRequest(start, node.Id);
            var route = DynamicExecution.Route(node.Type);
            var options = Options(start, node.Type, node.Id, node.TimeoutSeconds, node.MaxAttempts);
            if (node.Type == "end")
                return await Temporalio.Workflows.Workflow.ExecuteActivityAsync<WorkflowExecutionResult>(route.Activity, [request], options);

            var result = node.Type == "approval"
                ? await AwaitApprovalAsync(start, node, request)
                : await Temporalio.Workflows.Workflow.ExecuteActivityAsync<StepResult>(route.Activity, [request], options);
            if (result.Status != "completed")
                return new(start.RunId, result.Status, null, result.ErrorCode);
            if (node.Type == "parallel")
            {
                // The fork receipt activates this group in PostgreSQL. Start all members in pinned order.
                // Await all branches, even returned failures; join independently checks the durable receipts.
                var pending = node.Branches!.Select(id => ExecuteMemberAsync(start, plan, id)).ToArray();
                await Task.WhenAll(pending);
            }
            string? next = node.Type is "switch" or "approval" ? result.Route : node.Next;
            if (next is null || (node.Type is "switch" or "approval") && next != node.Default && !node.Cases.Any(x => x.Target == next))
                throw new ApplicationFailureException("Route outside pinned graph.", nonRetryable: true);
            cursor = next;
        }

        throw new ApplicationFailureException("Graph execution bound exceeded.", nonRetryable: true);
    }

    private static Task<StepResult> ExecuteMemberAsync(WorkflowStart start, CompiledWorkflowPlan plan, string id)
    {
        var member = DynamicExecution.Node(plan, id)
            ?? throw new ApplicationFailureException("Invalid parallel member.", nonRetryable: true);
        if (!member.IsExecutable)
            throw new ApplicationFailureException("Invalid parallel member.", nonRetryable: true);
        return Temporalio.Workflows.Workflow.ExecuteActivityAsync<StepResult>(DynamicExecution.Route(member.Type).Activity,
            [new DynamicNodeRequest(start, id)], Options(start, member.Type, id, member.TimeoutSeconds, member.MaxAttempts));
    }

    private static ActivityOptions Options(WorkflowStart start, string kind, string id, int seconds, int attempts) =>
        new()
        {
            TaskQueue = DefaultExecutionProfile.Queue(start.Scope, DynamicExecution.Route(kind).Queue),
            ActivityId = DynamicExecution.ActivityId(id),
            CancellationType = ActivityCancellationType.WaitCancellationCompleted,
            StartToCloseTimeout = TimeSpan.FromSeconds(seconds),
            ScheduleToCloseTimeout = TimeSpan.FromMinutes(2),
            HeartbeatTimeout = TimeSpan.FromSeconds(12),
            RetryPolicy = new RetryPolicy { MaximumAttempts = attempts, InitialInterval = TimeSpan.FromSeconds(1) }
        };
}
