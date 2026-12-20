using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Infrastructure;

/// <summary>Commit-safe projection cursor storage.</summary>
public interface IProjectionCheckpointStore
{
    /// <summary>Load consumer checkpoint; service identity only.</summary>
    Task<string?> LoadAsync(string consumer, CancellationToken ct);

    /// <summary>Commit position with applied events; do not skip late-committing rows.</summary>
    Task SaveAsync(ISqlSession session, ProjectScope scope, string consumer, string position, CancellationToken ct);
}
