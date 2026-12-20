namespace WionAgent.BuildingBlocks.Domain;

/// <summary>Non-secret immutable event envelope; payload uses versioned schema.</summary>
public sealed record DomainEvent(Guid EventId, ProjectScope Scope, string Type, int SchemaVersion, DateTimeOffset OccurredAt, string CorrelationId, string PayloadJson);
