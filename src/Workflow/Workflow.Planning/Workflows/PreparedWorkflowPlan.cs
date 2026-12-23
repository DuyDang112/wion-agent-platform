using WionAgent.Workflow.Definitions;

namespace WionAgent.Workflow.Planning.Workflows;

/// <summary>A compiler result paired with the capabilities resolved for that compilation.</summary>
public sealed class PreparedWorkflowPlan
{
    internal PreparedWorkflowPlan(CompiledWorkflowPlan plan, CapabilityDefinition[] capabilities)
    {
        Plan = plan;
        Capabilities = Array.AsReadOnly(capabilities);
    }

    public CompiledWorkflowPlan Plan { get; }

    public IReadOnlyList<CapabilityDefinition> Capabilities { get; }
}
