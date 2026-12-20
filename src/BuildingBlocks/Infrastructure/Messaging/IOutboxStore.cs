using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Infrastructure;

/// <summary>Outbox persistence and dispatcher claiming.</summary>
public interface IOutboxStore
{
    /// <summary>Write in same business transaction; unique dedupe key.</summary>
    Task EnqueueAsync(ISqlSession session, OutboxItem item, CancellationToken ct);

    /// <summary>Claim bounded batch with SKIP LOCKED or equivalent; privileged dispatcher only.</summary>
    Task<IReadOnlyList<OutboxLease>> ClaimAsync(int limit, TimeSpan leaseDuration, CancellationToken ct);

    /// <summary>Mark delivered only after engine acknowledgment; fence stale owners.</summary>
    Task<bool> AcknowledgeAsync(Guid id, string leaseToken, CancellationToken ct);

    /// <summary>Bound retry/backoff; dead-letter after configured threshold.</summary>
    Task<bool> RescheduleAsync(Guid id, string leaseToken, DateTimeOffset retryAt, string errorCode, CancellationToken ct);
}
