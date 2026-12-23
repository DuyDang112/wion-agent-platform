using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions.Execution;

/// <summary>Queue and workflow names shared by the dispatcher and workers.</summary>
public static class ExecutionTopology
{
    public const string WorkflowQueue = "wionagent.workflow.v4";
    public const string TaskQueue = "wionagent.task.v1";
    public const string AgentQueue = "wionagent.agent.v3";

    // Preserve the unsuffixed queues already published for the original local installation.
    private static readonly ProjectScope UnqualifiedQueueScope = new(
        Guid.Parse("10000000-0000-4000-8000-000000000001"), Guid.Parse("10000000-0000-4000-8000-000000000002"));

    public static string Queue(ProjectScope scope, string queue) =>
        scope == UnqualifiedQueueScope ? queue : $"{queue}.{scope.OrganizationId:N}.{scope.ProjectId:N}";

    public static string WorkflowId(ProjectScope scope, Guid run) =>
        $"wionagent/{scope.OrganizationId:N}/{scope.ProjectId:N}/{run:N}";
}
