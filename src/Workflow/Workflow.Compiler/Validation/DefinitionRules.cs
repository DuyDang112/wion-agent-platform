using WionAgent.Workflow.Definitions;

namespace WionAgent.Workflow.Compiler;

internal static class DefinitionRules
{
    internal static bool ValidKey(string? key) => key is { Length: >= 1 and <= 64 } &&
        key.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '.') &&
        key[0] is >= 'a' and <= 'z';

    internal static void ValidateCapability(CapabilityDefinition c)
    {
        if (McpToolBinding.IsHandler(c.HandlerKey) != (c.Mcp is not null) ||
            c.Mcp is { } mcp && (c.Kind != "tool" || !c.ReadOnly || mcp.ConnectionId == Guid.Empty ||
                 mcp.AuthMode is not ("bearer" or "client_credentials" or "token_exchange")) ||
            c.ModelVersionId == Guid.Empty || c.ModelVersionId.HasValue && c.Kind != "agent" || !ValidKey(c.Name) || c.Version < 1 || (!c.ReadOnly && c.Kind != "tool") ||
            c.Kind is not ("agent" or "activity" or "tool") ||
            !BoundedObjectSchema.IsSupported(c.InputSchema) ||
            !BoundedObjectSchema.IsSupported(c.OutputSchema) ||
            (c.TaskSpec is null ? c.HandlerKey is TaskSpec.HttpHandler or TaskSpec.RuleHandler or TaskSpec.DecisionHandler
                 or TaskSpec.TransformHandler or TaskSpec.ValidationHandler
                : TaskCompiler.CanonicalKind(c) is null) ||
            (c.Kind == "agent" ? c.Instruction is not { Length: > 0 and <= 4096 } || c.HandlerKey is not null
                : !ValidKey(c.HandlerKey) || c.Instruction is not null))
            throw new DefinitionException("Invalid or unsupported capability.");
    }

    internal static void ValidateNode(NodeDefinition n)
    {
        if (!ValidKey(n.Id) || n.Id == "input" || !ValidKey(n.InputFrom) ||
            n.TimeoutSeconds is < 1 or > 40 || n.MaxAttempts is < 1 or > 3 ||
            n.Cases is null || n.Cases.Length > 16)
            throw new DefinitionException("Invalid node metadata.");

        bool ordinary = n.Branches is null && n.Mappings is null && n.OutputSchema is null && n.ApprovalTimeoutSeconds is null;
        bool bare = n.Uses is null && n.Field is null && n.Cases.Length == 0 &&
                    n.Default is null && n.Outcome is null && ValidKey(n.Next);
        bool projection = n.Branches is null && n.ApprovalTimeoutSeconds is null &&
                    n.Mappings is { Length: >= 1 and <= 32 } &&
                    n.Mappings.All(x => x is not null && ValidKey(x.Source) &&
                        x.Target is { Length: >= 1 and <= 64 } && x.Field is { Length: >= 1 and <= 64 }) &&
                    n.Mappings.Select(x => x.Target).Distinct(StringComparer.Ordinal).Count() == n.Mappings.Length &&
                    n.OutputSchema is not null && BoundedObjectSchema.IsSupported(n.OutputSchema);
        var valid = n.Type switch
        {
            "agent" or "activity" or "tool" => ordinary && n.Uses is not null && ValidKey(n.Next) &&
                n.Field is null && n.Cases.Length == 0 && n.Default is null && n.Outcome is null,
            "switch" => ordinary && n.Uses is null && n.Next is null && n.Field is { Length: > 0 and <= 64 } &&
                ValidKey(n.Default) && n.Outcome is null && n.Cases.Length > 0 &&
                n.Cases.All(x => x is not null && ValidKey(x.Value) && ValidKey(x.Target)) &&
                n.Cases.Select(x => x.Value).Distinct(StringComparer.Ordinal).Count() == n.Cases.Length,
            "end" => ordinary && n.Uses is null && n.Next is null && n.Field is null &&
                n.Cases.Length == 0 && n.Default is null && ValidKey(n.Outcome),
            "parallel" => bare && n.Branches is { Length: >= 2 and <= 8 } &&
                n.Branches.All(ValidKey) && n.Branches.Distinct(StringComparer.Ordinal).Count() == n.Branches.Length &&
                n.Mappings is null && n.OutputSchema is null && n.ApprovalTimeoutSeconds is null,
            "map" or "join" => bare && projection,
            "approval" => n.Uses is null && n.Next is null && n.Field is null && n.Outcome is null &&
                n.Branches is null && n.Mappings is null && n.OutputSchema is null &&
                n.ApprovalTimeoutSeconds is >= 2 and <= 86_400 && ValidKey(n.Default) &&
                n.Cases.Length == 2 && n.Cases.All(x => x is not null && ValidKey(x.Target)) &&
                n.Cases.Select(x => x.Value).ToHashSet(StringComparer.Ordinal).SetEquals(["approve", "reject"]),
            _ => false
        };
        if (n.ConversationMemory && n.Type != "agent") throw new DefinitionException("Conversation memory requires an agent.");
        if (n.MemoryFrom is not null && (n.Type != "agent" || n.MemoryFrom.Length is < 1 or > 3 || !n.MemoryFrom.All(ValidKey))) throw new DefinitionException("Invalid memory binding.");
        if (n.MutationApproval is not null && (n.Type != "tool" || !ValidKey(n.MutationApproval))) throw new DefinitionException("Invalid mutation approval binding.");
        if (!valid) throw new DefinitionException($"Unsupported node shape: {n.Id}");
    }
}
