using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Contracts.Definitions;

public interface IDefinitionCatalog
{
    IReadOnlyList<CapabilityDefinition> Capabilities
    {
        get;
    }

    IReadOnlyList<WorkflowDefinition> Workflows
    {
        get;
    }

    IReadOnlyList<string> Examples
    {
        get;
    }

    AuthoringRequest? FindExample(string name);
}
