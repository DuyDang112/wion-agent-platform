using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Infrastructure;

/// <summary>Fenced lease; stale owners cannot acknowledge or release a newer lease.</summary>
public sealed record OutboxLease(OutboxItem Item, string LeaseToken, DateTimeOffset ExpiresAt);
