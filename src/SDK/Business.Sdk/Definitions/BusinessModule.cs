using Microsoft.Extensions.DependencyInjection;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Business.Sdk;

public interface IBusinessModule
{
    void ConfigureDefinitions(BusinessDefinitions definitions);
    void ConfigureServices(IServiceCollection services);
}

public sealed class BusinessDefinitions
{
    private readonly List<CapabilityDefinition> _capabilities = [];
    private readonly List<WorkflowDefinition> _workflows = [];
    public IReadOnlyList<CapabilityDefinition> Capabilities => _capabilities.AsReadOnly();
    public IReadOnlyList<WorkflowDefinition> Workflows => _workflows.AsReadOnly();

    public void Add(CapabilityDefinition definition) => _capabilities.Add(definition);
    public void Add(WorkflowDefinition definition) => _workflows.Add(definition);
}
