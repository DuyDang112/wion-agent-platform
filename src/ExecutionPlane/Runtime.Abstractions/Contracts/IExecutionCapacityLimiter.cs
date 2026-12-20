using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Provider and project backpressure outside workflow replay.</summary>
public interface IExecutionCapacityLimiter
{
    /// <summary>Acquire bounded active capacity respecting provider and tenant quota; caller releases lease; no long approval waits while holding slots.</summary>
    Task<Result<IAsyncDisposable>> AcquireAsync(ExecutionScope scope, string pool, CancellationToken ct);
}
