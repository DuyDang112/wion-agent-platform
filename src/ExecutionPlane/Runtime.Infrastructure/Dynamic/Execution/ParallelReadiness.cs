using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

internal static class ParallelReadiness
{
    internal static bool IsMember(CompiledWorkflowPlan plan, string id) =>
        plan.Nodes.Any(n => n.Type == "parallel" && n.Branches!.Contains(id, StringComparer.Ordinal));

    internal static bool Allows(CompiledWorkflowPlan plan, CompiledNode node, string? cursor)
    {
        var fork = plan.Nodes.SingleOrDefault(n => n.Type == "parallel" &&
            n.Branches!.Contains(node.Id, StringComparer.Ordinal));
        return fork is null ? cursor == node.Id : cursor == fork.Next;
    }

    internal static string[] Members(CompiledWorkflowPlan plan, string join) =>
        plan.Nodes.Single(n => n.Type == "parallel" && n.Next == join).Branches!;
}
