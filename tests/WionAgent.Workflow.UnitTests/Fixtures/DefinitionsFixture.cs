using WionAgent.Business.OrderManagement;
using WionAgent.Business.Sdk;
using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Serialization;

namespace WionAgent.Workflow.UnitTests.Fixtures;

internal static class DefinitionsFixture
{
    internal static WorkflowDefinition Read(string name) => YamlDefinitionReader.ReadWorkflow(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Definitions", "workflows", name + ".yaml")));

    internal static CapabilityDefinition[] Capabilities()
    {
        var module = new BusinessDefinitions();
        new OrderManagementModule().ConfigureDefinitions(module);
        return [.. module.Capabilities, .. Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Definitions", "agents"), "*.yaml")
            .Order(StringComparer.Ordinal).Select(path => YamlDefinitionReader.ReadCapability(File.ReadAllText(path)))];
    }
}
