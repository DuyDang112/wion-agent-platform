using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Application;

/// <summary>Durable audit writer; not ordinary logging.</summary>
public interface IAuditWriter
{
    /// <summary>Append once by event ID in caller transaction when auditing a mutation.</summary>
    Task AppendAsync(DomainEvent entry, CancellationToken ct);
}
