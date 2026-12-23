using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Contracts.Definitions;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Definitions.Features;

internal interface IListBusinessWorkflowsHandler : IHandler
{
    Task<Result<WorkflowDefinition[]>> HandleAsync(CancellationToken cancellationToken);
}

internal sealed class ListBusinessWorkflowsHandler(IDefinitionCatalog catalog) : IListBusinessWorkflowsHandler
{
    public Task<Result<WorkflowDefinition[]>> HandleAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Result<WorkflowDefinition[]>.Success(catalog.Workflows.ToArray()));
}
