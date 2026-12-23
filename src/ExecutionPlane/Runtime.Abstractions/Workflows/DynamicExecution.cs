using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Abstractions.Dynamic;

public static class DynamicExecution
{
    public const string WorkflowType = "wionagent.dynamic-workflow.v4";
    public const string PlanActivity = "wionagent.load-plan.v1";
    public const string AgentActivity = "wionagent.execute-agent.v1";
    public const string TaskActivity = "wionagent.execute-task.v1";
    public const string SwitchActivity = "wionagent.evaluate-condition.v1";
    public const string GraphActivity = "wionagent.graph-control.v2";
    public const string ApprovalActivity = "wionagent.open-approval.v3";
    public const string ApprovalResolveActivity = "wionagent.resolve-approval.v3";
    public const string ApprovalSignal = "approval-notified";
    public const string ApprovalUpdate = "approval-notify-ack";
    public const string FinishActivity = "wionagent.finish-dynamic.v1";
    public const string PlanStep = "$plan";

    public static bool IsScope(ExecutionScope s) =>
        s.Project.OrganizationId != Guid.Empty && s.Project.ProjectId != Guid.Empty &&
        s.DeploymentId != Guid.Empty && s.RunId != Guid.Empty &&
        s.StepKey is { Length: >= 1 and <= 64 } && s.AttemptNo >= 1 &&
        s.InvocationId == ExecutionIdentity.ForStep(s.RunId, s.StepKey);

    public static ExecutionScope Scope(WorkflowStart start, string step) =>
        new(start.Scope, start.RunId, start.DeploymentId, step, 1, start.Trace)
        {
            InvocationId = ExecutionIdentity.ForStep(start.RunId, step)
        };

    public static (string Activity, string Pool, string Queue) Route(string nodeType) => nodeType switch
    {
        "agent" => (AgentActivity, "agent", ExecutionTopology.AgentQueue),
        "task" => (TaskActivity, "task", ExecutionTopology.TaskQueue),
        "switch" => (SwitchActivity, "task", ExecutionTopology.WorkflowQueue),
        "join" or "map" => (GraphActivity, "task", ExecutionTopology.WorkflowQueue),
        "approval" => (ApprovalActivity, "task", ExecutionTopology.WorkflowQueue),
        "end" => (FinishActivity, "task", ExecutionTopology.WorkflowQueue),
        "plan" => (PlanActivity, "task", ExecutionTopology.WorkflowQueue),
        _ => throw new ArgumentException("Unsupported node type.")
    };

    public static string ActivityId(string step) => $"node:{step}";
    public static CompiledNode? Node(CompiledWorkflowPlan? plan, string id) =>
        plan?.Nodes.SingleOrDefault(n => n.Id == id);
}

public sealed record DynamicNodeRequest(WorkflowStart Start, string NodeId);
public sealed class DynamicExecutionRejectedException(string code) : Exception(code);

public sealed record ApprovalNotice(string NodeId, Guid CommandId);
public sealed record ApprovalObservation(DateTimeOffset Deadline, StepResult? Result);
