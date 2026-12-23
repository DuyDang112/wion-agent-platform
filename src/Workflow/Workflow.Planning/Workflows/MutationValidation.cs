using WionAgent.Workflow.Definitions;

namespace WionAgent.Workflow.Planning.Workflows;

/// <summary>Exactly one approved edge can unlock a mutation; its input is the exact input reviewed.</summary>
internal static class MutationValidation
{
    internal static void Validate(CompiledNode node, CapabilityDefinition capability,
        IReadOnlyDictionary<string, CompiledNode> nodes)
    {
        if (capability.ReadOnly)
        {
            if (node.MutationApproval is not null) throw new DefinitionException("Read-only capability cannot bind a mutation approval.");
            return;
        }
        if (!node.InvokesTool || node.MutationApproval is not { } gateId ||
            !nodes.TryGetValue(gateId, out var gate) || gate.Type != "approval" ||
            gate.InputFrom != node.InputFrom ||
            gate.Cases.Single(x => x.Value == "approve").Target != node.Id ||
            gate.Cases.Single(x => x.Value == "reject").Target == node.Id || gate.Default == node.Id ||
            nodes.Values.Any(n => n.Id != gateId && GraphValidation.Successors(n).Contains(node.Id)))
            throw new DefinitionException("Mutation requires an exclusive approved edge and identical approval input.");
    }
}
