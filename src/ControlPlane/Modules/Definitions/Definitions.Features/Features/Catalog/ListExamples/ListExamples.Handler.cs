using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Contracts.Definitions;

namespace WionAgent.ControlPlane.Definitions.Features;

internal interface IListExamplesHandler : IHandler
{
    Task<Result<string[]>> HandleAsync(CancellationToken cancellationToken);
}

internal sealed class ListExamplesHandler(IDefinitionCatalog catalog) : IListExamplesHandler
{
    public Task<Result<string[]>> HandleAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Result<string[]>.Success(catalog.Examples.ToArray()));
}
