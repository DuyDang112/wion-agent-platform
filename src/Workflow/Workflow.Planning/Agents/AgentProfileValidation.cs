using System.Text;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Workflow.Planning.Agents;

internal static class AgentProfileValidation
{
    internal static void Validate(CapabilityDefinition capability)
    {
        if (capability.AgentProfile is not { } profile) return;
        if (capability.Kind != "agent" || !capability.ReadOnly || profile.Knowledge is null ||
            profile.Knowledge.Length > 4 ||
            profile.Knowledge.Any(d => d is null || !DefinitionRules.ValidKey(d.Id) ||
                d.Version < 1 || string.IsNullOrWhiteSpace(d.Text) || Encoding.UTF8.GetByteCount(d.Text) > 768) ||
            profile.Knowledge.Select(d => d.Id).Distinct(StringComparer.Ordinal).Count() != profile.Knowledge.Length ||
            profile.RequireCitation && (profile.Knowledge.Length == 0 ||
                !BoundedObjectSchema.HasRequiredString(capability.OutputSchema, "citation")))
            throw new DefinitionException("Invalid advanced agent profile.");
    }

    internal static CapabilityDefinition? Function(CapabilityDefinition? capability,
        IReadOnlyDictionary<string, CapabilityDefinition> catalog)
    {
        if (capability?.AgentProfile?.ReadOnlyFunction is not { } reference) return null;
        if (!catalog.TryGetValue(reference, out var function) || function.Kind != "tool" || !function.ReadOnly ||
            (function.HandlerKey is not ("orders.http-lookup.v1" or "orders.mcp-lookup.v1") && !McpToolBinding.IsHandler(function.HandlerKey)) ||
            !BoundedObjectSchema.CanBind(capability.InputSchema, function.InputSchema))
            throw new DefinitionException("Function must be a registered read-only connector compatible with the admitted input.");
        return function;
    }

    internal static void Memory(CompiledNode node, CapabilityDefinition capability,
        IReadOnlyDictionary<string, CompiledNode> nodes, HashSet<string> dominators)
    {
        if (node.MemoryFrom is not { } sources) return;
        if (capability.AgentProfile?.AllowRunMemory != true ||
            sources.Length is < 1 or > 3 || sources.Distinct(StringComparer.Ordinal).Count() != sources.Length ||
            sources.Any(s => s == node.Id || !dominators.Contains(s) ||
                !nodes.TryGetValue(s, out var source) || source.Type != "agent"))
            throw new DefinitionException("Memory requires an opted-in agent and completed dominating agent nodes.");
    }
}
