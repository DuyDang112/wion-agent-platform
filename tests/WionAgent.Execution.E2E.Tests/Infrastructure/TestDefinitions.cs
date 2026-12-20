using WionAgent.Business.OrderManagement;
using WionAgent.Business.Sdk;
using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Serialization;

namespace WionAgent.Execution.E2E.Tests.Infrastructure;

internal sealed class TestDefinitions(string root)
{
    internal string WorkflowYaml(string name) => File.ReadAllText(Path.Combine(root, "definitions/workflows",name+".yaml"));
    internal WorkflowDefinition Read(string name) => YamlDefinitionReader.ReadWorkflow(WorkflowYaml(name));

    internal CapabilityDefinition[] Capabilities()
    {
        var module = new BusinessDefinitions();
        new OrderManagementModule().ConfigureDefinitions(module);
        return [.. module.Capabilities, .. Directory.GetFiles(Path.Combine(root, "definitions/agents"), "*.yaml")
            .Order(StringComparer.Ordinal).Select(path => YamlDefinitionReader.ReadCapability(File.ReadAllText(path)))];
    }
}
