using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Durable execution journal port independent of telemetry.</summary>
public interface IExecutionJournalWriter
{
    /// <summary>Append idempotent execution evidence; couple to receipts/results when needed.</summary>
    Task<Result<Unit>> RecordAsync(ExecutionScope scope, DomainEvent entry, CancellationToken ct);
}
