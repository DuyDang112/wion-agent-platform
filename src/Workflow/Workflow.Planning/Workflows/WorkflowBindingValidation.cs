using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Planning.Agents;

namespace WionAgent.Workflow.Planning.Workflows;

internal static class WorkflowBindingValidation
{
    internal static void Validate(
        WorkflowDefinition document,
        IReadOnlyDictionary<string, CompiledNode> nodes,
        IReadOnlyDictionary<string, string> outputSchemas,
        IReadOnlyDictionary<string, CapabilityDefinition> executable)
    {
        var order = GraphValidation.Topological(document.Entrypoint, nodes);
        var groups = ParallelValidation.Validate(nodes);
        var dominators = GraphValidation.Dominators(document.Entrypoint, nodes, order);
        foreach (var node in nodes.Values)
        {
            var dominatingNodes = dominators[node.Id];
            if (!outputSchemas.TryGetValue(node.InputFrom, out var schema) ||
                node.InputFrom != "input" && !dominatingNodes.Contains(node.InputFrom) ||
                node.InputFrom == "input" && node.Type == "end")
            {
                throw new DefinitionException($"Input not guaranteed on every path: {node.Id}");
            }

            if (node.Type == "parallel" && node.Branches!.Any(branch => nodes[branch].InputFrom != node.InputFrom))
            {
                throw new DefinitionException("Parallel members must use the same pinned fork input.");
            }

            if (node.Type is "map" or "join")
            {
                ProjectionValidation.Validate(
                    node,
                    outputSchemas,
                    dominatingNodes,
                    groups.TryGetValue(node.Id, out var members) ? members : []);
            }

            if (executable.TryGetValue(node.Id, out var capability))
            {
                ValidateExecutable(node, capability, nodes, dominatingNodes, schema);
            }

            if (node.Type == "switch" && !BoundedObjectSchema.HasRequiredString(schema, node.Field!))
            {
                throw new DefinitionException($"Switch field is not a required string: {node.Id}");
            }
        }

        ValidateWorkflowLimits(document, nodes);
    }

    private static void ValidateExecutable(
        CompiledNode node,
        CapabilityDefinition capability,
        IReadOnlyDictionary<string, CompiledNode> nodes,
        HashSet<string> dominators,
        string schema)
    {
        MutationValidation.Validate(node, capability, nodes);
        AgentProfileValidation.Memory(node, capability, nodes, dominators);
        if (node.ConversationMemory && capability.AgentProfile?.AllowConversationMemory != true)
        {
            throw new DefinitionException("Conversation memory is not enabled by this capability.");
        }

        if (!BoundedObjectSchema.CanBind(schema, capability.InputSchema))
        {
            throw new DefinitionException($"Incompatible binding: {node.Id}");
        }
    }

    private static void ValidateWorkflowLimits(WorkflowDefinition document, IReadOnlyDictionary<string, CompiledNode> nodes)
    {
        var conversations = nodes.Values.Where(node => node.ConversationMemory).ToArray();
        if (conversations.Length > 1 || conversations.Length == 1 &&
            (nodes.Count != 2 || conversations[0].MemoryFrom is not null ||
             nodes.Values.Where(node => node.Type == "end").Any(node => node.InputFrom != conversations[0].Id)))
        {
            throw new DefinitionException("Conversation workflows require one opted-in writer and direct accepted terminal output.");
        }

        var calls = nodes.Values
            .Where(node => node.Type == "agent")
            .Sum(node => node.FunctionVersionId is null ? 1 : 2);
        if (calls > document.MaxModelCalls)
        {
            throw new DefinitionException("Graph exceeds model-call cap.");
        }
    }
}
