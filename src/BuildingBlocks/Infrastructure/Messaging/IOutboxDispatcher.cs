using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Infrastructure;

/// <summary>Worker loop dispatches durable commands.</summary>
public interface IOutboxDispatcher
{
    /// <summary>Send leased commands; acknowledge on confirmation; handle ambiguous engine acceptance via stable IDs.</summary>
    Task<int> DispatchBatchAsync(int maxItems, CancellationToken ct);
}
