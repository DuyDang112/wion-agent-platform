using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Infrastructure;

/// <summary>Secret retrieval at invocation time.</summary>
public interface ISecretResolver
{
    /// <summary>Authorize workload and version; plaintext lives only in memory and never enters logs/history.</summary>
    Task<Result<string>> ResolveAsync(ProjectScope scope, SecretReference reference, CancellationToken ct);
}
