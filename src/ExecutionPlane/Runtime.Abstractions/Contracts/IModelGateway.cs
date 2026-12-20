using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Exclusive metered inference boundary.</summary>
public interface IModelGateway
{
    /// <summary>Authorize exact pin, replay receipt or atomically claim and reserve; send once, settle known or retain unknown liability. No unmetered retries.</summary>
    Task<Result<ModelResult>> InferAsync(ModelRequest request, CancellationToken ct);
}
