using WionAgent.Workflow.Definitions;

namespace WionAgent.Workflow.Planning.Workflows;

internal static class GraphValidation
{
    internal static IEnumerable<string> Successors(CompiledNode node) => node.Type switch
    {
        "end" => [],
        "switch" or "approval" => node.Cases.Select(x => x.Target).Append(node.Default!).Distinct(StringComparer.Ordinal),
        "parallel" => node.Branches!,
        _ => [node.Next!]
    };

    internal static string[] Topological(string entry, IReadOnlyDictionary<string, CompiledNode> nodes)
    {
        var marks = new Dictionary<string, bool>(StringComparer.Ordinal);
        var order = new List<string>();
        void Visit(string id)
        {
            if (!nodes.TryGetValue(id, out var node)) throw new DefinitionException("Missing graph target.");
            if (marks.TryGetValue(id, out var complete))
            {
                if (!complete) throw new DefinitionException("Graph cycle is forbidden.");
                return;
            }
            marks[id] = false;
            foreach (var next in Successors(node)) Visit(next);
            marks[id] = true;
            order.Add(id);
        }
        Visit(entry);
        if (order.Count != nodes.Count) throw new DefinitionException("Unreachable node.");
        order.Reverse();
        return order.ToArray();
    }

    internal static Dictionary<string, HashSet<string>> Dominators(string entry,
        IReadOnlyDictionary<string, CompiledNode> nodes, string[] order)
    {
        var predecessors = nodes.Keys.ToDictionary(x => x, _ => new List<string>(), StringComparer.Ordinal);
        foreach (var node in nodes.Values)
            foreach (var next in Successors(node)) predecessors[next].Add(node.Id);

        var result = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var id in order)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (id != entry)
            {
                var incoming = predecessors[id];
                set.UnionWith(result[incoming[0]]);
                foreach (var prev in incoming.Skip(1)) set.IntersectWith(result[prev]);
            }
            result.Add(id, set);
            set.Add(id);
        }
        // Exclude self, so input cannot bind its own unexecuted output.
        foreach (var (id, set) in result) set.Remove(id);
        return result;
    }
}
