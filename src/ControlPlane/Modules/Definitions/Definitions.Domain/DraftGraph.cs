using WionAgent.BuildingBlocks.Domain;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Definitions.Domain;

public static class DraftGraph
{
    public static Result<Unit> ValidateReferences(WorkflowDefinition workflow)
    {
        var nodes = (workflow.Nodes ?? []).OfType<NodeDefinition>().ToArray();
        var identifiers = nodes.Select(node => node.Id).ToHashSet(StringComparer.Ordinal);
        var targets = nodes.SelectMany(ControlTargets)
            .Prepend(workflow.Entrypoint)
            .Concat(nodes.SelectMany(DataReferences));
        if (targets.Any(target => !string.IsNullOrEmpty(target) && !identifiers.Contains(target)))
        {
            return Result<Unit>.Failure(new Error(
                "definition_rejected",
                "Missing graph target.",
                ErrorKind.Validation));
        }

        return Result<Unit>.Success(default);
    }

    private static IEnumerable<string?> ControlTargets(NodeDefinition node) => node.Type switch
    {
        "end" => [],
        "parallel" => node.Branches ?? [],
        "switch" or "approval" => (node.Cases ?? []).OfType<BranchDefinition>()
            .Select(branch => branch.Target)
            .Append(node.Default),
        _ => [node.Next]
    };

    private static IEnumerable<string?> DataReferences(NodeDefinition node)
    {
        var sources = (node.Mappings ?? []).OfType<FieldMapping>()
            .Select(mapping => mapping.Source)
            .Prepend(node.InputFrom)
            .Where(source => source != "input");

        return sources.Concat(node.MemoryFrom ?? []).Append(node.MutationApproval);
    }
}
