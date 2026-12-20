using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Infrastructure;

/// <summary>Durable non-sampled execution events.</summary>
public interface IEventJournal
{
    /// <summary>Append with unique producer key/event ID; transactional with state when possible.</summary>
    Task AppendAsync(ISqlSession session, DomainEvent entry, CancellationToken ct);

    /// <summary>Read authorized journal; cursor safe for late commits, not raw max sequence.</summary>
    Task<Page<DomainEvent>> ReadAsync(ProjectScope scope, PageRequest page, CancellationToken ct);
}
