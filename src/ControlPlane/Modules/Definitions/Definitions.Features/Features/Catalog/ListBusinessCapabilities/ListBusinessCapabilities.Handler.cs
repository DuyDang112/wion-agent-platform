using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Contracts.Definitions;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Definitions.Features;

internal interface IListBusinessCapabilitiesHandler : IHandler
{
    Task<Result<CapabilityDefinition[]>> HandleAsync(CancellationToken cancellationToken);
}

internal sealed class ListBusinessCapabilitiesHandler(IDefinitionCatalog catalog) : IListBusinessCapabilitiesHandler
{
    public Task<Result<CapabilityDefinition[]>> HandleAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Result<CapabilityDefinition[]>.Success(catalog.Capabilities.ToArray()));
}
