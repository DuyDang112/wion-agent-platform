using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Operational health projection, independent of financial truth.</summary>
public interface IWorkerHealthReader
{
    /// <summary>Return authorized aggregate lag, active slots and freshness; no fabricated healthy status for missing metrics.</summary>
    Task<Result<IReadOnlyList<WorkerPoolHealth>>> ReadAsync(ProjectScope scope, CancellationToken ct);
}
