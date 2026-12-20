using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Framework-neutral invocation of one bounded agent.</summary>
public interface IAgentRuntime
{
    /// <summary>Use metered model gateway, approved tools, bounded iterations; validate output schema.</summary>
    Task<Result<AgentResult>> ExecuteAsync(AgentRequest request, CancellationToken ct);
}
