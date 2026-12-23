using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
namespace WionAgent.Runtime.MAF;

public interface IModelProviderPreflight
{
    Task<Result<Unit>> CheckAsync(ExecutionScope scope, PinnedModelRoute route, CancellationToken ct);
}
