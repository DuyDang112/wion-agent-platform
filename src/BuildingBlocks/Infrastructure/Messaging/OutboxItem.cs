using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Infrastructure;

/// <summary>Durable command envelope; no secrets, stable identity across dispatch retries.</summary>
public sealed record OutboxItem(Guid Id, ProjectScope Scope, string Type, string PayloadJson, string DeduplicationKey, DateTimeOffset AvailableAt, TraceContext Trace);
