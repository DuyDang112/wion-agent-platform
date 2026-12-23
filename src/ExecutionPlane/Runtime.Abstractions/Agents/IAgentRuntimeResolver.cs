using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Choose registered runtime adapter from pinned agent version.</summary>
public interface IAgentRuntimeResolver
{
    /// <summary>Reject unregistered runtime; no silent fallback or version mutation.</summary>
    Task<Result<IAgentRuntime>> ResolveAsync(ProjectScope scope, Guid agentVersionId, CancellationToken ct);
}
