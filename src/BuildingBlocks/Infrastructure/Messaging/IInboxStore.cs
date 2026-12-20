using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Infrastructure;

/// <summary>Transactional consumer idempotency.</summary>
public interface IInboxStore
{
    /// <summary>Register once in same transaction as projection/business changes; return false on exact replay.</summary>
    Task<bool> TryRegisterAsync(ISqlSession session, ProjectScope scope, Guid eventId, string consumer, CancellationToken ct);
}
