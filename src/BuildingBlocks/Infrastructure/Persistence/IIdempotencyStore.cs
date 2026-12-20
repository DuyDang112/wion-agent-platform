using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Infrastructure;

/// <summary>Transaction-local deduplication for business commands.</summary>
public interface IIdempotencyStore
{
    /// <summary>Claim unique key atomically; exact replay returns original response, changed fingerprint returns conflict; no separate transaction.</summary>
    Task<IdempotencyClaim> ClaimAsync(ISqlSession session, ProjectScope scope, string operation, string key, string fingerprint, CancellationToken ct);

    /// <summary>Persist committed response in same transaction as mutation and outbox. Rollback removes incomplete claim.</summary>
    Task CompleteAsync(ISqlSession session, ProjectScope scope, string operation, string key, string responseJson, CancellationToken ct);
}
