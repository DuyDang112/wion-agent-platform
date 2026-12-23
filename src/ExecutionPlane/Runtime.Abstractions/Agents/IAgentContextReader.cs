using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Resolve exact pinned knowledge, completed in-run memory and optional confirmed tool receipt.
/// The implementation rechecks live authority and does not accept user/model-supplied source IDs.</summary>
public interface IAgentContextReader
{
    Task<Result<AgentContextSnapshot>> ReadAsync(ExecutionScope scope, bool includeFunction, CancellationToken ct);
}
