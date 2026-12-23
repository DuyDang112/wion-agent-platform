using WionAgent.Workflow.Definitions;

namespace WionAgent.Workflow.Planning.Workflows;

internal static class WorkflowNodeRules
{
    internal static bool IsKnownType(string type) =>
        type is "agent" or "task" or "switch" or "parallel" or "join" or "map" or "approval" or "end";

    internal static void Validate(NodeDefinition n)
    {
        if (!DefinitionRules.ValidKey(n.Id) || n.Id == "input" || !DefinitionRules.ValidKey(n.InputFrom) ||
            n.TimeoutSeconds is < 1 or > 40 || n.MaxAttempts is < 1 or > 3 ||
            n.Cases is null || n.Cases.Length > 16)
            throw new DefinitionException("Invalid node metadata.");

        bool ordinary = n.Branches is null && n.Mappings is null && n.OutputSchema is null && n.ApprovalTimeoutSeconds is null;
        bool bare = n.Uses is null && n.Field is null && n.Cases.Length == 0 &&
                    n.Default is null && n.Outcome is null && DefinitionRules.ValidKey(n.Next);
        bool projection = n.Branches is null && n.ApprovalTimeoutSeconds is null &&
                    n.Mappings is { Length: >= 1 and <= 32 } &&
                    n.Mappings.All(x => x is not null && DefinitionRules.ValidKey(x.Source) &&
                        x.Target is { Length: >= 1 and <= 64 } && x.Field is { Length: >= 1 and <= 64 }) &&
                    n.Mappings.Select(x => x.Target).Distinct(StringComparer.Ordinal).Count() == n.Mappings.Length &&
                    n.OutputSchema is not null && BoundedObjectSchema.IsSupported(n.OutputSchema);
        var valid = n.Type switch
        {
            "agent" or "task" => ordinary && DefinitionRules.ValidReference(n.Uses) && DefinitionRules.ValidKey(n.Next) &&
                n.Field is null && n.Cases.Length == 0 && n.Default is null && n.Outcome is null,
            "switch" => ordinary && n.Uses is null && n.Next is null && n.Field is { Length: > 0 and <= 64 } &&
                DefinitionRules.ValidKey(n.Default) && n.Outcome is null && n.Cases.Length > 0 &&
                n.Cases.All(x => x is not null && DefinitionRules.ValidKey(x.Value) && DefinitionRules.ValidKey(x.Target)) &&
                n.Cases.Select(x => x.Value).Distinct(StringComparer.Ordinal).Count() == n.Cases.Length,
            "end" => ordinary && n.Uses is null && n.Next is null && n.Field is null &&
                n.Cases.Length == 0 && n.Default is null && DefinitionRules.ValidKey(n.Outcome),
            "parallel" => bare && n.Branches is { Length: >= 2 and <= 8 } &&
                n.Branches.All(DefinitionRules.ValidKey) && n.Branches.Distinct(StringComparer.Ordinal).Count() == n.Branches.Length &&
                n.Mappings is null && n.OutputSchema is null && n.ApprovalTimeoutSeconds is null,
            "map" or "join" => bare && projection,
            "approval" => n.Uses is null && n.Next is null && n.Field is null && n.Outcome is null &&
                n.Branches is null && n.Mappings is null && n.OutputSchema is null &&
                n.ApprovalTimeoutSeconds is >= 2 and <= 86_400 && DefinitionRules.ValidKey(n.Default) &&
                n.Cases.Length == 2 && n.Cases.All(x => x is not null && DefinitionRules.ValidKey(x.Target)) &&
                n.Cases.Select(x => x.Value).ToHashSet(StringComparer.Ordinal).SetEquals(["approve", "reject"]),
            _ => false
        };
        if (n.ConversationMemory && n.Type != "agent") throw new DefinitionException("Conversation memory requires an agent.");
        if (n.MemoryFrom is not null && (n.Type != "agent" || n.MemoryFrom.Length is < 1 or > 3 || !n.MemoryFrom.All(DefinitionRules.ValidKey))) throw new DefinitionException("Invalid memory binding.");
        if (n.MutationApproval is not null && (n.Type != "task" || !DefinitionRules.ValidKey(n.MutationApproval))) throw new DefinitionException("Invalid mutation approval binding.");
        if (!valid) throw new DefinitionException($"Unsupported node shape: {n.Id}");
    }
}
