using WionAgent.Business.OrderManagement;
using WionAgent.Business.Sdk;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Api;

internal sealed class BusinessCatalog
{
    internal CapabilityDefinition[] Capabilities { get; }
    internal WorkflowDefinition[] Workflows { get; }
    public BusinessCatalog()
    {
        var definitions = new BusinessDefinitions();
        new OrderManagementModule().ConfigureDefinitions(definitions);
        Capabilities = definitions.Capabilities.ToArray();
        Workflows = definitions.Workflows.ToArray();
    }
}
