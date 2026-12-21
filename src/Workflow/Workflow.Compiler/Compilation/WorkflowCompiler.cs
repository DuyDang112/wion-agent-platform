using WionAgent.Workflow.Definitions;

namespace WionAgent.Workflow.Compiler;

public sealed class DefinitionException(string message) : Exception(message);

/// <summary>Compiles a bounded acyclic graph. Resolve references at publish, never at workflow replay.</summary>
public sealed class WorkflowCompiler
{
    public const string Version = "dag-v1";
    public const string ExtendedVersion = "dag-v2";
    public const string TaskVersion = "dag-v3";

    public CompiledWorkflowPlan Compile(WorkflowDefinition document, IEnumerable<CapabilityDefinition> capabilities)
    {
        if (document.ApiVersion != "wionagent.io/v1" || !DefinitionRules.ValidKey(document.Name) ||
            document.Version < 1 || !DefinitionRules.ValidKey(document.Entrypoint) || document.Nodes is not { Length: >= 1 and <= 32 } ||
            document.MaxModelCalls is < 0 or > 8 || document.MaxCostUsd is < 0 or > 100 ||
            decimal.Round(document.MaxCostUsd, 8) != document.MaxCostUsd ||
            !BoundedObjectSchema.IsSupported(document.InputSchema))
            throw new DefinitionException("Invalid workflow metadata, bounds or input schema.");

        var catalog = new Dictionary<string, CapabilityDefinition>(StringComparer.Ordinal);
        foreach (var capability in capabilities)
        {
            if (capability is null) throw new DefinitionException("Null capability.");
            DefinitionRules.ValidateCapability(capability);
            AgentProfileValidation.Validate(capability);
            if (!catalog.TryAdd(capability.Reference, capability))
                throw new DefinitionException("Duplicate capability reference.");
        }

        var nodes = new Dictionary<string, CompiledNode>(StringComparer.Ordinal);
        var outputSchemas = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["input"] = document.InputSchema
        };
        foreach (var authored in document.Nodes)
        {
            if (authored is null) throw new DefinitionException("Null node.");
            var source = authored;
            TaskKind? taskKind = null;
            if (source.Type == "task")
            {
                if (!TaskCompiler.ValidReference(source.Uses) || !catalog.TryGetValue(source.Uses!, out var task) ||
                    TaskCompiler.CanonicalKind(task) is not { } kind)
                    throw new DefinitionException("Task reference must resolve to an exact supported task version.");
                taskKind = kind;
                source = source with { Type = task.Kind };
            }
            DefinitionRules.ValidateNode(source);
            if (nodes.ContainsKey(source.Id)) throw new DefinitionException("Duplicate node ID.");
            CapabilityDefinition? capability = null;
            if (source.Type is "agent" or "activity" or "tool")
            {
                if (source.Uses is null || !catalog.TryGetValue(source.Uses, out capability) ||
                    capability.Kind != source.Type || taskKind is null && capability.TaskSpec is not null)
                    throw new DefinitionException($"Capability not registered: {source.Id}");
                outputSchemas.Add(source.Id, capability.OutputSchema);
            }

            var function = AgentProfileValidation.Function(capability, catalog);
            var functionPin = function is null ? ((Guid Id, string Digest)?)null : DefinitionContent.Pin(function);
            var pin = capability is null ? ((Guid Id, string Digest)?)null : DefinitionContent.Pin(capability);
            if (source.Type is "map" or "join") outputSchemas.Add(source.Id, source.OutputSchema!);
            var node = new CompiledNode(source.Id, source.Type, source.InputFrom, pin?.Id, pin?.Digest,
                source.Next, source.Field, source.Cases.OrderBy(x => x.Value, StringComparer.Ordinal).ToArray(),
                source.Default, source.Outcome, source.TimeoutSeconds, source.MaxAttempts)
            {
                Branches = source.Branches?.Order(StringComparer.Ordinal).ToArray(),
                Mappings = source.Mappings?.OrderBy(x => x.Target, StringComparer.Ordinal).ToArray(),
                OutputSchema = source.OutputSchema,
                ApprovalTimeoutSeconds = source.ApprovalTimeoutSeconds,
                MutationApproval = source.MutationApproval,
                MemoryFrom = source.MemoryFrom?.Order(StringComparer.Ordinal).ToArray(),
                ConversationMemory = source.ConversationMemory,
                FunctionVersionId = functionPin?.Id,
                FunctionDigest = functionPin?.Digest,
                TaskKind = taskKind
            };
            if (!nodes.TryAdd(node.Id, node)) throw new DefinitionException("Duplicate node ID.");
        }

        var order = GraphValidation.Topological(document.Entrypoint, nodes);
        var groups = ParallelValidation.Validate(nodes);
        var dominators = GraphValidation.Dominators(document.Entrypoint, nodes, order);
        foreach (var node in nodes.Values)
        {
            if (!outputSchemas.TryGetValue(node.InputFrom, out var schema) ||
                node.InputFrom != "input" && !dominators[node.Id].Contains(node.InputFrom) ||
                node.InputFrom == "input" && node.Type == "end")
                throw new DefinitionException($"Input not guaranteed on every path: {node.Id}");

            if (node.Type == "parallel" && node.Branches!.Any(b => nodes[b].InputFrom != node.InputFrom))
                throw new DefinitionException("Parallel members must use the same pinned fork input.");
            if (node.Type is "map" or "join")
                ProjectionValidation.Validate(node, outputSchemas, dominators[node.Id],
                    groups.TryGetValue(node.Id, out var members) ? members : []);
            if (node.IsExecutable)
            {
                var cap = catalog.Values.Single(x => DefinitionContent.Pin(x).Id == node.CapabilityVersionId);
                MutationValidation.Validate(node, cap, nodes);
                AgentProfileValidation.Memory(node, cap, nodes, dominators[node.Id]);
                if (node.ConversationMemory && cap.AgentProfile?.AllowConversationMemory != true)
                    throw new DefinitionException("Conversation memory is not enabled by this capability.");
                if (!BoundedObjectSchema.CanBind(schema, cap.InputSchema))
                    throw new DefinitionException($"Incompatible binding: {node.Id}");
            }
            if (node.Type == "switch" && !BoundedObjectSchema.HasRequiredString(schema, node.Field!))
                throw new DefinitionException($"Switch field is not a required string: {node.Id}");
        }

        // One explicit memory writer; terminal output must be that accepted agent's output.
        var conversations = nodes.Values.Where(n => n.ConversationMemory).ToArray();
        if (conversations.Length > 1 || conversations.Length == 1 &&
            (nodes.Count != 2 || conversations[0].MemoryFrom is not null ||
             nodes.Values.Where(n => n.Type == "end").Any(n => n.InputFrom != conversations[0].Id)))
            throw new DefinitionException("Conversation workflows require one opted-in writer and direct accepted terminal output.");
        if (nodes.Values.Where(n => n.Type == "agent").Sum(n => n.FunctionVersionId is null ? 1 : 2) > document.MaxModelCalls)
            throw new DefinitionException("Graph exceeds model-call cap.");

        var ordered = nodes.Values.OrderBy(n => n.Id, StringComparer.Ordinal).ToArray();
        var semantics = ordered.Any(n => n.TaskKind is not null) ? TaskVersion :
            ordered.Any(n => n.Type is "parallel" or "join" or "map" or "approval") ? ExtendedVersion : Version;
        var plan = new CompiledWorkflowPlan(semantics, document.Name, document.Version, Guid.Empty,
            document.Entrypoint, document.InputSchema, document.MaxModelCalls, decimal.Parse(document.MaxCostUsd.ToString("0.########", System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture), ordered);
        return plan with { WorkflowVersionId = DefinitionContent.Id(DefinitionContent.Encode(plan)) };
    }
}
