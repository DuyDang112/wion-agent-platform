using System.Globalization;
using WionAgent.Workflow.Planning.Tasks;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Workflow.Planning;

public static class DefinitionRules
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
                : TaskCapabilityValidator.CanonicalKind(c) is null) ||
            (c.Kind == "agent" ? c.Instruction is not { Length: > 0 and <= 4096 } || c.HandlerKey is not null
                : !ValidKey(c.HandlerKey) || c.Instruction is not null))
            throw new DefinitionException("Invalid or unsupported capability.");
    }

    public static bool ValidReference(string? reference)
    {
        if (reference is null)
        {
            return false;
        }

        var at = reference.IndexOf('@', StringComparison.Ordinal);
        return at > 0 && ValidKey(reference[..at]) &&
            int.TryParse(reference.AsSpan(at + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var version) &&
            version > 0 && reference.AsSpan(at + 1).SequenceEqual(version.ToString(CultureInfo.InvariantCulture));
    }

    public static bool ValidDigest(string? digest) =>
        digest is { Length: 64 } && digest.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}
