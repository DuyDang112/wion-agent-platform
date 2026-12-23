using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Planning.Tasks;

namespace WionAgent.Workflow.Planning.Workflows;

/// <summary>Checks a compiled plan and the shapes of resolved capabilities without storage access.</summary>
public static class WorkflowPlanValidator
{
    public static bool IsValid(CompiledWorkflowPlan plan)
    {
        if (plan.CompilerVersion != CompiledWorkflowPlan.CurrentVersion ||
            plan.Nodes is not { Length: >= 1 and <= 32 })
        {
            return false;
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in plan.Nodes)
        {
            if (node is null || !HasValidShape(node) || !ids.Add(node.Id))
            {
                return false;
            }
        }

        return ids.Contains(plan.Entrypoint) && plan.WorkflowVersionId == ComputeVersionId(plan) &&
            HasValidGraph(plan);
    }

    private static bool HasValidGraph(CompiledWorkflowPlan plan)
    {
        var nodes = plan.Nodes.ToDictionary(node => node.Id, StringComparer.Ordinal);
        var forks = plan.Nodes.Where(node => node.Type == "parallel").ToArray();
        if (forks.Any(fork => !HasValidMembers(fork, nodes)) ||
            plan.Nodes.Any(node => node.Cases.Any(branch => branch is null) ||
                GraphValidation.Successors(node).Any(target => target is null || !nodes.ContainsKey(target))))
        {
            return false;
        }

        try
        {
            var order = GraphValidation.Topological(plan.Entrypoint, nodes);
            _ = ParallelValidation.Validate(nodes);
            var dominators = GraphValidation.Dominators(plan.Entrypoint, nodes, order);
            return forks.All(fork => fork.InputFrom == "input" ||
                nodes.TryGetValue(fork.InputFrom, out var source) &&
                source.ProducesOutput && dominators[fork.Id].Contains(source.Id));
        }
        catch (DefinitionException)
        {
            return false;
        }
    }

    private static bool HasValidMembers(CompiledNode fork, Dictionary<string, CompiledNode> nodes) =>
        fork.Next is not null && fork.Branches is { Length: >= 2 and <= 8 } members &&
        members.SequenceEqual(members.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)) &&
        members.All(id => id is not null && nodes.TryGetValue(id, out var member) && member.InputFrom == fork.InputFrom);

    public static bool MatchesCapability(CompiledNode node, CapabilityDefinition capability)
    {
        if (capability.ReadOnly != (node.MutationApproval is null) || !capability.ReadOnly && !node.InvokesTool)
        {
            return false;
        }

        return node.Type switch
        {
            "agent" => capability is { Kind: "agent", TaskSpec: null } && node.TaskKind is null,
            "task" => node.TaskKind is { } kind && TaskCapabilityValidator.CanonicalKind(capability) == kind,
            _ => false
        };
    }

    public static bool IsReadOnlyFunction(CapabilityDefinition capability) =>
        capability is { Kind: "tool", ReadOnly: true, TaskSpec: null };

    internal static Guid ComputeVersionId(CompiledWorkflowPlan plan) =>
        DefinitionContent.Id(DefinitionContent.Encode(plan with
        {
            WorkflowVersionId = Guid.Empty
        }));

    private static bool HasValidShape(CompiledNode node)
    {
        if (!WorkflowNodeRules.IsKnownType(node.Type) || !DefinitionRules.ValidKey(node.Id) ||
            !DefinitionRules.ValidKey(node.InputFrom) || node.Cases is null ||
            (node.Type == "task") != node.TaskKind.HasValue ||
            node.TaskKind is { } taskKind && !Enum.IsDefined(taskKind))
        {
            return false;
        }

        var capabilityMatches = node.IsExecutable
            ? IsPin(node.CapabilityVersionId, node.CapabilityDigest)
            : node.CapabilityVersionId is null && node.CapabilityDigest is null;
        var functionMatches = node.FunctionVersionId is null && node.FunctionDigest is null ||
            node.Type == "agent" && IsPin(node.FunctionVersionId, node.FunctionDigest);
        return capabilityMatches && functionMatches;
    }

    private static bool IsPin(Guid? version, string? digest) =>
        version.HasValue && version.Value != Guid.Empty && DefinitionRules.ValidDigest(digest);
}
