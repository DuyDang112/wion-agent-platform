using WionAgent.Workflow.Definitions;

namespace WionAgent.Workflow.Planning.Workflows;

/// <summary>Structured fork/join regions: no nested groups, arbitrary joins or branch-to-branch dependencies.</summary>
internal static class ParallelValidation
{
    internal static Dictionary<string, string[]> Validate(IReadOnlyDictionary<string, CompiledNode> nodes)
    {
        var parents = nodes.Keys.ToDictionary(id => id, _ => new List<string>(), StringComparer.Ordinal);
        foreach (var n in nodes.Values)
            foreach (var target in GraphValidation.Successors(n))
                parents[target].Add(n.Id);

        var groups = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var fork in nodes.Values.Where(n => n.Type == "parallel"))
        {
            if (!nodes.TryGetValue(fork.Next!, out var join) || join.Type != "join" ||
                !groups.TryAdd(join.Id, fork.Branches!) ||
                !parents[join.Id].ToHashSet(StringComparer.Ordinal).SetEquals(fork.Branches!))
                throw new DefinitionException("Parallel region needs an exclusive join.");
            foreach (var branch in fork.Branches!)
            {
                var member = nodes[branch];
                if (!member.IsExecutable || member.Next != join.Id ||
                    parents[branch].Count != 1 || parents[branch][0] != fork.Id)
                    throw new DefinitionException("Invalid parallel member; only independent executable nodes are supported.");
            }
        }
        if (nodes.Values.Any(n => n.Type == "join" && !groups.ContainsKey(n.Id)))
            throw new DefinitionException("Join without a parallel fork.");
        return groups;
    }
}
