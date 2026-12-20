using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Infrastructure;

/// <summary>Idempotent read-model projection.</summary>
public interface IProjectionConsumer
{
    /// <summary>Apply revision-aware update with inbox marker in one transaction; ignore stale duplicate, detect gaps.</summary>
    Task<Result<Unit>> ApplyAsync(DomainEvent entry, CancellationToken ct);
}
