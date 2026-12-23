using WionAgent.Workflow.Definitions;

namespace WionAgent.Workflow.Planning.Workflows;

internal static class ProjectionValidation
{
    internal static void Validate(CompiledNode node, IReadOnlyDictionary<string, string> schemas,
        HashSet<string> dominating, string[] parallelMembers)
    {
        foreach (var mapping in node.Mappings!)
        {
            if (!schemas.TryGetValue(mapping.Source, out var source) ||
                mapping.Source != "input" && !dominating.Contains(mapping.Source) &&
                !parallelMembers.Contains(mapping.Source, StringComparer.Ordinal) ||
                !BoundedObjectSchema.CanMapField(source, mapping.Field, node.OutputSchema!, mapping.Target))
                throw new DefinitionException($"Invalid mapping on node {node.Id}.");
        }
        if (!BoundedObjectSchema.CoversRequired(node.OutputSchema!, node.Mappings!.Select(x => x.Target)))
            throw new DefinitionException($"Missing required mapping on {node.Id}.");
    }
}
