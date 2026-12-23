using WionAgent.Business.OrderManagement;
using WionAgent.Business.Sdk;
using WionAgent.ControlPlane.Contracts.Definitions;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Definitions.Infrastructure;

internal sealed class DefinitionCatalog : IDefinitionCatalog
{
    private readonly ExampleCatalog examples = new();

    public DefinitionCatalog()
    {
        var definitions = new BusinessDefinitions();
        new OrderManagementModule().ConfigureDefinitions(definitions);
        Capabilities = definitions.Capabilities.ToArray();
        Workflows = definitions.Workflows.ToArray();
    }

    public IReadOnlyList<CapabilityDefinition> Capabilities
    {
        get;
    }

    public IReadOnlyList<WorkflowDefinition> Workflows
    {
        get;
    }

    public IReadOnlyList<string> Examples => examples.Names;

    public AuthoringRequest? FindExample(string name) => examples.Find(name);
}
