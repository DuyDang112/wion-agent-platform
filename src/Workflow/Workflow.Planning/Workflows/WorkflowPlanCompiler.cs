using System.Globalization;
using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Planning.Agents;
using WionAgent.Workflow.Planning.Tasks;

namespace WionAgent.Workflow.Planning.Workflows;

/// <summary>Compiles a bounded acyclic graph from dependencies resolved before publication.</summary>
public sealed class WorkflowPlanCompiler
{
    public CompiledWorkflowPlan Compile(WorkflowDefinition document, IEnumerable<CapabilityDefinition> capabilities) =>
        Prepare(document, capabilities).Plan;

    public PreparedWorkflowPlan Prepare(WorkflowDefinition document, IEnumerable<CapabilityDefinition> capabilities)
    {
        ValidateMetadata(document);
        var catalog = BuildCatalog(capabilities);
        var nodes = new Dictionary<string, CompiledNode>(StringComparer.Ordinal);
        var executable = new Dictionary<string, CapabilityDefinition>(StringComparer.Ordinal);
        var outputSchemas = new Dictionary<string, string>(StringComparer.Ordinal) { ["input"] = document.InputSchema };
        foreach (var source in document.Nodes)
        {
            if (source is null)
            {
                throw new DefinitionException("Null node.");
            }

            WorkflowNodeRules.Validate(source);
            if (nodes.ContainsKey(source.Id))
            {
                throw new DefinitionException("Duplicate node ID.");
            }

            var capability = ResolveCapability(source, catalog, out var taskKind);
            var node = BuildNode(source, capability, AgentProfileValidation.Function(capability, catalog), taskKind);
            nodes.Add(node.Id, node);
            if (capability is not null)
            {
                executable.Add(node.Id, capability);
                outputSchemas.Add(node.Id, capability.OutputSchema);
            }
            else if (node.Type is "map" or "join")
            {
                outputSchemas.Add(node.Id, source.OutputSchema!);
            }
        }

        WorkflowBindingValidation.Validate(document, nodes, outputSchemas, executable);
        var plan = BuildPlan(document, nodes.Values);
        return new(plan, catalog.Values.ToArray());
    }

    private static Dictionary<string, CapabilityDefinition> BuildCatalog(IEnumerable<CapabilityDefinition> capabilities)
    {
        var catalog = new Dictionary<string, CapabilityDefinition>(StringComparer.Ordinal);
        foreach (var capability in capabilities)
        {
            if (capability is null)
            {
                throw new DefinitionException("Null capability.");
            }

            DefinitionRules.ValidateCapability(capability);
            AgentProfileValidation.Validate(capability);
            if (!catalog.TryAdd(capability.Reference, capability))
            {
                throw new DefinitionException("Duplicate capability reference.");
            }
        }

        return catalog;
    }

    private static CapabilityDefinition? ResolveCapability(
        NodeDefinition source,
        IReadOnlyDictionary<string, CapabilityDefinition> catalog,
        out TaskKind? taskKind)
    {
        taskKind = null;
        if (source.Type is not ("agent" or "task"))
        {
            return null;
        }

        if (source.Uses is null || !catalog.TryGetValue(source.Uses, out var capability))
        {
            throw new DefinitionException($"Capability not registered: {source.Id}");
        }

        if (source.Type == "task")
        {
            taskKind = TaskCapabilityValidator.CanonicalKind(capability) ??
                throw new DefinitionException($"Capability is not a task: {source.Id}");
        }
        else if (capability.Kind != "agent")
        {
            throw new DefinitionException($"Capability is not an agent: {source.Id}");
        }

        return capability;
    }

    private static CompiledNode BuildNode(
        NodeDefinition source,
        CapabilityDefinition? capability,
        CapabilityDefinition? function,
        TaskKind? taskKind)
    {
        var pin = capability is null ? ((Guid Id, string Digest)?)null : DefinitionContent.Pin(capability);
        var functionPin = function is null ? ((Guid Id, string Digest)?)null : DefinitionContent.Pin(function);
        return new CompiledNode(
            source.Id,
            source.Type,
            source.InputFrom,
            pin?.Id,
            pin?.Digest,
            source.Next,
            source.Field,
            source.Cases.OrderBy(branch => branch.Value, StringComparer.Ordinal).ToArray(),
            source.Default,
            source.Outcome,
            source.TimeoutSeconds,
            source.MaxAttempts)
        {
            Branches = source.Branches?.Order(StringComparer.Ordinal).ToArray(),
            Mappings = source.Mappings?.OrderBy(mapping => mapping.Target, StringComparer.Ordinal).ToArray(),
            OutputSchema = source.OutputSchema,
            ApprovalTimeoutSeconds = source.ApprovalTimeoutSeconds,
            MutationApproval = source.MutationApproval,
            MemoryFrom = source.MemoryFrom?.Order(StringComparer.Ordinal).ToArray(),
            ConversationMemory = source.ConversationMemory,
            FunctionVersionId = functionPin?.Id,
            FunctionDigest = functionPin?.Digest,
            TaskKind = taskKind
        };
    }

    private static CompiledWorkflowPlan BuildPlan(WorkflowDefinition document, IEnumerable<CompiledNode> nodes)
    {
        var budget = decimal.Parse(
            document.MaxCostUsd.ToString("0.########", CultureInfo.InvariantCulture),
            CultureInfo.InvariantCulture);
        var plan = new CompiledWorkflowPlan(
            CompiledWorkflowPlan.CurrentVersion,
            document.Name,
            document.Version,
            Guid.Empty,
            document.Entrypoint,
            document.InputSchema,
            document.MaxModelCalls,
            budget,
            nodes.OrderBy(node => node.Id, StringComparer.Ordinal).ToArray());
        return plan with
        {
            WorkflowVersionId = WorkflowPlanValidator.ComputeVersionId(plan)
        };
    }

    private static void ValidateMetadata(WorkflowDefinition document)
    {
        if (document.ApiVersion != "wionagent.io/v1" || !DefinitionRules.ValidKey(document.Name) ||
            document.Version < 1 || !DefinitionRules.ValidKey(document.Entrypoint) ||
            document.Nodes is not { Length: >= 1 and <= 32 } || document.MaxModelCalls is < 0 or > 8 ||
            document.MaxCostUsd is < 0 or > 100 || decimal.Round(document.MaxCostUsd, 8) != document.MaxCostUsd ||
            !BoundedObjectSchema.IsSupported(document.InputSchema))
        {
            throw new DefinitionException("Invalid workflow metadata, bounds or input schema.");
        }
    }
}
