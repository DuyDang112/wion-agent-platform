using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Contracts.Definitions;
using WionAgent.ControlPlane.Definitions.Domain;

namespace WionAgent.ControlPlane.Definitions.Features;

internal interface IGetExampleHandler : IHandler
{
    Task<Result<AuthoringRequest>> HandleAsync(
        string name,
        CancellationToken cancellationToken);
}

internal sealed class GetExampleHandler(IDefinitionCatalog catalog) : IGetExampleHandler
{
    public Task<Result<AuthoringRequest>> HandleAsync(
        string name,
        CancellationToken cancellationToken) =>
        Task.FromResult(catalog.FindExample(name) is { } example
            ? Result<AuthoringRequest>.Success(example)
            : Result<AuthoringRequest>.Failure(DraftErrors.NotFound));
}
