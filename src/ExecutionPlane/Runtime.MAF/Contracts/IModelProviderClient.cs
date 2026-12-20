using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.MAF;

/// <summary>Adapter-local provider inference seam.</summary>
public interface IModelProviderClient
{
    /// <summary>Perform one metered attempt after reservation; expose ambiguous usage without automatic untracked retries.</summary>
    Task<Result<ModelResult>> SendAsync(ModelRequest request, CancellationToken ct);
}
